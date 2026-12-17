using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.StartOAuthConnection;

public sealed record StartOAuthConnectionCommand(Guid connectionId) : IRequest<UseCaseResult>;

/// <summary>Where to send the user, and the opaque state the provider will hand back to the redirect page.</summary>
public sealed record OAuthAuthorizationResponse(Guid ConnectionId, string ProviderCode, string AuthorizationUrl, string State,
    DateTimeOffset ExpiresAt);
