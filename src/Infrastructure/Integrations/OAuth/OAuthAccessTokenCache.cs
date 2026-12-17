using System.Collections.Concurrent;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

/// <summary>Singleton in-memory access-token cache. Access tokens are never persisted.</summary>
public sealed class OAuthAccessTokenCache : IOAuthAccessTokenCache
{
    private readonly ConcurrentDictionary<Guid, CachedAccessToken> values = new();

    public bool TryGet(Guid credentialId, out CachedAccessToken token) => values.TryGetValue(credentialId, out token!);

    public void Set(Guid credentialId, CachedAccessToken token) => values[credentialId] = token;

    public void Remove(Guid credentialId) => values.TryRemove(credentialId, out _);
}
