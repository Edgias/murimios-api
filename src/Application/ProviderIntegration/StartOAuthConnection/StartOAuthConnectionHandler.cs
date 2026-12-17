using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.StartOAuthConnection;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;

/// <summary>
/// Begins the OAuth 2.0 authorisation-code flow for a connection whose provider has an OAuth profile. The state is
/// a protected, expiring payload carrying the tenant, connection and PKCE verifier; nothing is stored.
/// </summary>
public sealed class StartOAuthConnectionHandler(IPlatformDbContext db, IEnumerable<IOAuthProviderProfile> profiles,
    IOAuthStateProtector states, ITenantContext tenant, IRequestActorContext actor, TimeProvider clock)
    : IRequestHandler<StartOAuthConnectionCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(StartOAuthConnectionCommand message, CancellationToken cancellationToken)
    {
        IntegrationConnection? connection = await db.IntegrationConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == message.connectionId, cancellationToken);
        if (connection is null) return UseCaseResults.NotFound();
        if (connection.Status == IntegrationConnectionStatus.Disabled)
            return Conflict("integration_connection_disabled", "A disabled connection cannot be authorised.");
        IOAuthProviderProfile? profile = profiles.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase));
        if (profile is null)
            return Conflict("oauth_not_supported", $"Provider '{connection.ProviderCode}' does not use the OAuth connection flow.");

        DateTimeOffset now = clock.GetUtcNow();
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = states.Protect(new OAuthState(tenant.TenantId, connection.Id, verifier, Base64Url(RandomNumberGenerator.GetBytes(16)), now));
        Uri authorization;
        try { authorization = profile.BuildAuthorizationUri(state, challenge); }
        catch (InvalidOperationException exception) { return Conflict("oauth_provider_not_configured", exception.Message); }

        string json = JsonSerializer.Serialize(new { connection.Id, connection.ProviderCode });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, actor.Subject, actor.MembershipId,
            "OAuthAuthorizationStarted", nameof(IntegrationConnection), connection.Id, null, actor.ScopeOrganisationNodeId, json,
            Activity.Current?.TraceId.ToString()));
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Ok(new OAuthAuthorizationResponse(connection.Id, connection.ProviderCode, authorization.AbsoluteUri,
            state, now.Add(states.Lifetime)));
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
