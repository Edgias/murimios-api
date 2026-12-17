using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.SelectProviderAccount;

public sealed record SelectProviderAccountCommand(Guid connectionId, SelectProviderAccountRequest request) : IRequest<UseCaseResult>;

public sealed record SelectProviderAccountRequest(string AccountId);

public sealed record SelectedProviderAccountResponse(Guid ConnectionId, string ProviderCode, string AccountId, string AccountName, uint Version);
