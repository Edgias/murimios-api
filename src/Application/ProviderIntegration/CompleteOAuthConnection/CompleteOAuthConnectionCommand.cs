using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.CompleteOAuthConnection;

public sealed record CompleteOAuthConnectionCommand(Guid connectionId, CompleteOAuthConnectionRequest request) : IRequest<UseCaseResult>;

/// <summary>
/// What the provider sent to the redirect page. <paramref name="Parameters"/> carries any other callback query values
/// the provider adds (for example QuickBooks <c>realmId</c>).
/// </summary>
public sealed record CompleteOAuthConnectionRequest(string State, string Code, IReadOnlyDictionary<string, string>? Parameters);
