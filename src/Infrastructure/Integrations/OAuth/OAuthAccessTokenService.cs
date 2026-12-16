using System.Data;
using System.Diagnostics;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.AuditEvent;
using EdgIQ.MurimiOS.Domain.IntegrationConnection;
using EdgIQ.MurimiOS.Domain.NotificationRecord;
using EdgIQ.MurimiOS.Domain.OutboxMessage;
using EdgIQ.MurimiOS.Domain.TenantMembership;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using AuditEvent = global::EdgIQ.MurimiOS.Domain.AuditEvent.AuditEvent;
using IntegrationConnection = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnection;
using IntegrationConnectionStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationConnectionStatus;
using IntegrationCredential = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredential;
using IntegrationCredentialStatus = global::EdgIQ.MurimiOS.Domain.IntegrationConnection.IntegrationCredentialStatus;
using NotificationRecord = global::EdgIQ.MurimiOS.Domain.NotificationRecord.NotificationRecord;
using NotificationSeverity = global::EdgIQ.MurimiOS.Domain.NotificationRecord.NotificationSeverity;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

/// <summary>
/// Shared OAuth access-token source for API handlers and worker adapters (task 20, reused by task 19).
/// Access tokens live only in the process cache. A refresh runs under a per-connection advisory lock, re-reads the
/// newest credential (another process may have rotated it), and persists a rotated refresh token with its own
/// SaveChanges before returning, so a later failure in the caller cannot lose it. A refused grant moves the
/// connection to NeedsReconnect, revokes the dead credential, notifies integration managers and raises an outbox
/// event, then throws a non-retriable <see cref="ProviderAdapterException"/>.
/// </summary>
public sealed class OAuthAccessTokenService(IPlatformDbContext db, IEnumerable<IOAuthProviderProfile> profiles,
    IIntegrationCredentialProtector protector, IOAuthAccessTokenCache cache, ITenantContext tenant, TimeProvider clock,
    ILogger<OAuthAccessTokenService> logger) : IProviderAccessTokenSource
{
    /// <summary>Tokens closer than this to expiry are refreshed before use.</summary>
    public static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(2);
    public const string ReconnectEventType = "integration.connection.reconnect_required";
    public const string ActorName = "oauth-token-service";

    public Task<OAuthAccess> GetAccessAsync(Guid connectionId, CancellationToken cancellationToken) =>
        AccessAsync(connectionId, null, cancellationToken);

    public Task<OAuthAccess> RefreshAfterUnauthorizedAsync(Guid connectionId, string rejectedAccessToken, CancellationToken cancellationToken) =>
        AccessAsync(connectionId, rejectedAccessToken, cancellationToken);

    private async Task<OAuthAccess> AccessAsync(Guid connectionId, string? rejected, CancellationToken cancellationToken)
    {
        IntegrationConnection connection = await db.IntegrationConnections.AsNoTracking().SingleOrDefaultAsync(x => x.Id == connectionId, cancellationToken)
            ?? throw new ProviderAdapterException("integration_connection_missing", "The integration connection was not found.", false);
        EnsureUsable(connection);
        IOAuthProviderProfile profile = profiles.FirstOrDefault(x => x.ProviderCode.Equals(connection.ProviderCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new ProviderAdapterException("oauth_not_supported", $"Provider '{connection.ProviderCode}' has no OAuth profile.", false);

        DateTimeOffset now = clock.GetUtcNow();
        IntegrationCredential? credential = await CurrentCredentialAsync(connectionId, now, tracked: false, cancellationToken);
        if (credential is null) throw Reconnect("No active OAuth credential is stored for this connection.");
        if (Cached(credential.Id, now, rejected) is { } hit) return Access(connection, hit);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        if (db.Database.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) == true)
        {
            string lockKey = $"integration-credential:{connectionId:N}";
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", cancellationToken);
        }
        // Another process may have refreshed (and rotated) while this one waited for the lock.
        credential = await CurrentCredentialAsync(connectionId, now, tracked: true, cancellationToken);
        if (credential is null) { await transaction.CommitAsync(cancellationToken); throw Reconnect("No active OAuth credential is stored for this connection."); }
        if (Cached(credential.Id, now, rejected) is { } winner) { await transaction.CommitAsync(cancellationToken); return Access(connection, winner); }

        OAuthCredentialSecret secret = OAuthCredentialSecret.TryParse(protector.Unprotect(credential.ProtectedReference))
            ?? throw new ProviderAdapterException("oauth_credential_invalid", "The stored credential is not an OAuth refresh-token credential.", false);
        OAuthTokenResponse issued;
        try { issued = await profile.RefreshAsync(secret.RefreshToken, cancellationToken); }
        catch (OAuthGrantRevokedException exception)
        {
            await RequireReconnectAsync(connectionId, credential, exception.Message, now, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogWarning("OAuth grant for connection {ConnectionId} ({ProviderCode}) was refused; the connection needs a reconnect.",
                connectionId, connection.ProviderCode);
            throw Reconnect("The provider refused the stored authorisation. Reconnect the account.");
        }

        Guid credentialId = credential.Id;
        if (issued.RefreshToken is { } rotated && !rotated.Equals(secret.RefreshToken, StringComparison.Ordinal))
        {
            int version = (await db.IntegrationCredentials.Where(x => x.ConnectionId == connectionId)
                .MaxAsync(x => (int?)x.CredentialVersion, cancellationToken) ?? 0) + 1;
            (string protectedReference, string fingerprint) = protector.Protect(
                OAuthCredentialSecret.Create(rotated, issued.Scope ?? secret.Scope, now).Serialize());
            var replacement = new IntegrationCredential(Guid.NewGuid(), connectionId, version, OAuthCredentialSecret.SecretProvider,
                protectedReference, fingerprint, now, issued.RefreshTokenExpiresAt is { } expiry && expiry > now ? expiry : credential.ExpiresAt,
                now, ActorName, credential.Id);
            credential.Supersede(replacement.Id, now);
            db.IntegrationCredentials.Add(replacement);
            db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, ActorName, null, "CredentialRotated",
                nameof(IntegrationCredential), replacement.Id, null, null,
                JsonSerializer.Serialize(new { replacement.ConnectionId, replacement.CredentialVersion, replacement.Fingerprint, Reason = "oauth_refresh_token_rotated" }),
                Activity.Current?.TraceId.ToString()));
            await db.SaveChangesAsync(cancellationToken);
            cache.Remove(credential.Id);
            credentialId = replacement.Id;
        }
        await transaction.CommitAsync(cancellationToken);
        var token = new CachedAccessToken(issued.AccessToken, issued.AccessTokenExpiresAt);
        cache.Set(credentialId, token);
        return Access(connection, token);
    }

    private CachedAccessToken? Cached(Guid credentialId, DateTimeOffset now, string? rejected)
    {
        if (!cache.TryGet(credentialId, out CachedAccessToken token)) return null;
        if (rejected is not null && token.AccessToken.Equals(rejected, StringComparison.Ordinal)) { cache.Remove(credentialId); return null; }
        return token.ExpiresAt - RefreshMargin > now ? token : null;
    }

    private Task<IntegrationCredential?> CurrentCredentialAsync(Guid connectionId, DateTimeOffset now, bool tracked, CancellationToken cancellationToken)
    {
        IQueryable<IntegrationCredential> query = tracked ? db.IntegrationCredentials : db.IntegrationCredentials.AsNoTracking();
        return query.Where(x => x.ConnectionId == connectionId && x.Status == IntegrationCredentialStatus.Active
                && x.ValidFrom <= now && (x.ExpiresAt == null || x.ExpiresAt > now))
            .OrderByDescending(x => x.CredentialVersion).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task RequireReconnectAsync(Guid connectionId, IntegrationCredential credential, string reason, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        IntegrationConnection connection = await db.IntegrationConnections.SingleAsync(x => x.Id == connectionId, cancellationToken);
        if (connection.Status != IntegrationConnectionStatus.Disabled)
            connection.RequireReconnect(now, IProviderAccessTokenSource.ReconnectRequiredCode, Truncate(reason, 2_000));
        credential.Revoke(now, ActorName);
        cache.Remove(credential.Id);
        string json = JsonSerializer.Serialize(new { ConnectionId = connection.Id, connection.ProviderCode, connection.Name, CredentialId = credential.Id, credential.CredentialVersion });
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), tenant.TenantId, now, ActorName, null, "ConnectionReconnectRequired",
            nameof(IntegrationConnection), connection.Id, null, null, json, Activity.Current?.TraceId.ToString()));
        db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenant.TenantId, ReconnectEventType, json, now));
        foreach (Guid recipient in await ManagersAsync(cancellationToken))
            db.Notifications.Add(new NotificationRecord(Guid.NewGuid(), recipient, "integrations.reconnect_required",
                Truncate($"Reconnect {connection.Name}", 200),
                Truncate($"The {connection.ProviderCode} connection '{connection.Name}' stopped syncing because the provider no longer accepts its authorisation. Reconnect it to resume.", 2_000),
                NotificationSeverity.Warning, nameof(IntegrationConnection), connection.Id, $"/integrations/connections/{connection.Id}"));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Active members whose role or explicit grants include integrations.manage.</summary>
    private async Task<Guid[]> ManagersAsync(CancellationToken cancellationToken)
    {
        TenantRole[] roles = Enum.GetValues<TenantRole>().Where(role => PlatformPermissions.ForRole(role).Contains(PlatformPermissions.IntegrationsManage)).ToArray();
        Guid[] granted = await db.MembershipPermissionGrants.AsNoTracking()
            .Where(x => x.Permission == PlatformPermissions.IntegrationsManage).Select(x => x.MembershipId).ToArrayAsync(cancellationToken);
        return await db.TenantMemberships.AsNoTracking()
            .Where(x => x.Status == MembershipStatus.Active && (roles.Contains(x.Role) || granted.Contains(x.Id)))
            .Select(x => x.Id).Take(50).ToArrayAsync(cancellationToken);
    }

    private static void EnsureUsable(IntegrationConnection connection)
    {
        if (connection.Status == IntegrationConnectionStatus.NeedsReconnect) throw Reconnect("The connection is waiting for a user to reconnect it.");
        if (connection.Status == IntegrationConnectionStatus.Disabled)
            throw new ProviderAdapterException("integration_connection_disabled", "The connection is disabled.", false);
    }

    private static OAuthAccess Access(IntegrationConnection connection, CachedAccessToken token) =>
        new(connection.Id, connection.ProviderCode, token.AccessToken, token.ExpiresAt, connection.ConfigurationJson);

    private static ProviderAdapterException Reconnect(string message) =>
        new(IProviderAccessTokenSource.ReconnectRequiredCode, message, false, 401);

    private static string Truncate(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];
}
