namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>Process-local cache of OAuth access tokens keyed by the credential they were obtained with.</summary>
public interface IOAuthAccessTokenCache
{
    bool TryGet(Guid credentialId, out CachedAccessToken token);
    void Set(Guid credentialId, CachedAccessToken token);
    void Remove(Guid credentialId);
}

public sealed record CachedAccessToken(string AccessToken, DateTimeOffset ExpiresAt);
