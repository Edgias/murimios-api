namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>
/// Hands out a current OAuth access token for a connection, refreshing (and persisting a rotated refresh token)
/// when needed. Usable from API handlers and from worker adapters; it runs on the caller's tenant-scoped context.
/// When the provider refuses the grant the connection moves to NeedsReconnect, the dead credential is revoked,
/// integration managers are notified, and a non-retriable <see cref="ProviderAdapterException"/> with code
/// <see cref="ReconnectRequiredCode"/> is thrown.
/// </summary>
public interface IProviderAccessTokenSource
{
    public const string ReconnectRequiredCode = "oauth_reconnect_required";

    Task<OAuthAccess> GetAccessAsync(Guid connectionId, CancellationToken cancellationToken);

    /// <summary>Call after the provider rejected <paramref name="rejectedAccessToken"/> with 401; forces one refresh.</summary>
    Task<OAuthAccess> RefreshAfterUnauthorizedAsync(Guid connectionId, string rejectedAccessToken, CancellationToken cancellationToken);
}

/// <summary>An access token plus the connection facts an adapter needs alongside it.</summary>
public sealed record OAuthAccess(Guid ConnectionId, string ProviderCode, string AccessToken, DateTimeOffset ExpiresAt,
    string ConnectionConfigurationJson);
