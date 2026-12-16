using System.Data;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.CompleteOAuthConnection;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using IntegrationCredential = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredential;
using IntegrationCredentialStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredentialStatus;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

/// <summary>
/// Finishes the OAuth 2.0 authorisation-code flow: validates the protected state, exchanges the code, stores the
/// refresh token as a new credential version through the credential protector, merges provider callback values
/// into the connection configuration, and reactivates a connection that was waiting for a reconnect.
/// A draft connection stays a draft so the user can finish provider-specific setup before activating it.
/// </summary>
public sealed class CompleteOAuthConnectionHandler(IPlatformDbContext db, IEnumerable<IOAuthProviderProfile> profiles,
    IOAuthStateProtector states, IIntegrationCredentialProtector protector, IOAuthAccessTokenCache tokens,
    ITenantContext tenant, IRequestActorContext actor, TimeProvider clock)
    : IRequestHandler<CompleteOAuthConnectionCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(CompleteOAuthConnectionCommand message, CancellationToken cancellationToken)
    {
        CompleteOAuthConnectionRequest? request = message.request;
        IntegrationConnection? connection = await db.IntegrationConnections.SingleOrDefaultAsync(x => x.Id == message.connectionId, cancellationToken);
        if (connection is null) return UseCaseResults.NotFound();
        if (connection.Status == IntegrationConnectionStatus.Disabled)
            return Conflict("integration_connection_disabled", "A disabled connection cannot be authorised.");
        IOAuthProviderProfile? profile = profiles.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return Conflict("oauth_not_supported", $"Provider '{connection.ProviderCode}' does not use the OAuth connection flow.");
        if (request is null || string.IsNullOrWhiteSpace(request.State) || string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 4_000)
            return Bad("oauth_callback_invalid", "The provider's state and code are required.");
        OAuthState? state = states.Unprotect(request.State.Trim());
        if (state is null || state.TenantId != tenant.TenantId || state.ConnectionId != connection.Id)
            return Bad("oauth_state_invalid", "The authorisation state is invalid, expired or belongs to another connection. Start the connection again.");

        OAuthTokenResponse issued;
        try { issued = await profile.ExchangeCodeAsync(request.Code.Trim(), state.CodeVerifier, cancellationToken); }
        catch (OAuthGrantRevokedException exception) { return Bad("oauth_code_rejected", exception.Message); }
        catch (ProviderAdapterException exception) { return Unavailable(exception.Code, exception.Message); }
        catch (HttpRequestException) { return Unavailable("oauth_provider_unavailable", "The provider's token endpoint could not be reached."); }
        if (string.IsNullOrWhiteSpace(issued.RefreshToken))
            return Conflict("oauth_refresh_token_missing", "The provider did not issue a refresh token; check that offline access is among the requested scopes.");

        IReadOnlyDictionary<string, string> configuration;
        try { configuration = profile.ConfigurationFromCallback(request.Parameters ?? new Dictionary<string, string>(), issued); }
        catch (ArgumentException exception) { return Bad("oauth_callback_invalid", exception.Message); }

        DateTimeOffset now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
            {
                string lockKey = $"integration-credential:{connection.Id:N}";
                await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", cancellationToken);
            }
            if (configuration.Count > 0) connection.Update(connection.Name, Merge(connection.ConfigurationJson, configuration));
            IntegrationCredential? current = await db.IntegrationCredentials.SingleOrDefaultAsync(x => x.ConnectionId == connection.Id
                && x.Status == IntegrationCredentialStatus.Active, cancellationToken);
            int version = (await db.IntegrationCredentials.Where(x => x.ConnectionId == connection.Id)
                .MaxAsync(x => (int?)x.CredentialVersion, cancellationToken) ?? 0) + 1;
            var secret = OAuthCredentialSecret.Create(issued.RefreshToken, issued.Scope, now);
            (string protectedReference, string fingerprint) = protector.Protect(secret.Serialize());
            var credential = new IntegrationCredential(Guid.NewGuid(), connection.Id, version, OAuthCredentialSecret.SecretProvider,
                protectedReference, fingerprint, now, issued.RefreshTokenExpiresAt is { } expiry && expiry > now ? expiry : null,
                now, actor.Subject, current?.Id);
            if (current is not null) { current.Supersede(credential.Id, now); tokens.Remove(current.Id); }
            db.IntegrationCredentials.Add(credential);
            bool reconnected = connection.Status == IntegrationConnectionStatus.NeedsReconnect;
            if (reconnected) connection.Activate(now);

            string json = JsonSerializer.Serialize(new
            {
                connection.Id, connection.ProviderCode, connection.Status, CredentialId = credential.Id, credential.CredentialVersion,
                credential.Fingerprint, Reconnected = reconnected, ConfigurationKeys = configuration.Keys.Order(StringComparer.Ordinal).ToArray()
            });
            db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
                "OAuthConnected", nameof(IntegrationConnection), connection.Id, null, actor.ScopeOrganisationNodeId, json,
                Activity.Current?.TraceId.ToString()));
            db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, "Integration.OAuthConnected", json, now));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            tokens.Set(credential.Id, new CachedAccessToken(issued.AccessToken, issued.AccessTokenExpiresAt));
            int feeds = await db.IntegrationFeeds.CountAsync(x => x.ConnectionId == connection.Id
                && x.Status != Domain.IntegrationFeed.IntegrationFeedStatus.Disabled, cancellationToken);
            return UseCaseResults.Ok(ToConnection(connection, credential, feeds));
        }
        catch (ArgumentException exception) { await transaction.RollbackAsync(cancellationToken); return Bad("oauth_credential_invalid", exception.Message); }
        catch (InvalidOperationException exception) { await transaction.RollbackAsync(cancellationToken); return Conflict("oauth_connection_conflict", exception.Message); }
        catch (DbUpdateException exception) { await transaction.RollbackAsync(cancellationToken); return Conflict("oauth_connection_conflict", exception.InnerException?.Message ?? exception.Message); }
    }

    private static string Merge(string configurationJson, IReadOnlyDictionary<string, string> values)
    {
        JsonObject root = JsonNode.Parse(string.IsNullOrWhiteSpace(configurationJson) ? "{}" : configurationJson) as JsonObject ?? new JsonObject();
        foreach ((string key, string value) in values) root[key] = value;
        return root.ToJsonString();
    }

    private static IntegrationConnectionResponse ToConnection(IntegrationConnection x, IntegrationCredential credential, int feedCount) =>
        new(x.Id, x.ProviderCode, x.Name, x.Category, x.Status, x.Health, x.CreatedAt, x.CreatedBy, x.ActivatedAt,
            x.LastSucceededAt, x.LastFailedAt, x.LastErrorCode, x.LastErrorMessage, x.RateLimitRemaining,
            x.RateLimitResetAt, x.DisabledAt, credential.CredentialVersion, credential.Fingerprint, credential.ExpiresAt, feedCount, x.Version);

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });

    private static UseCaseResult Unavailable(string code, string message) => UseCaseResults.Problem(detail: message, statusCode: 502,
        title: "OAuth provider unavailable", extensions: new Dictionary<string, object?> { ["code"] = code });
}
