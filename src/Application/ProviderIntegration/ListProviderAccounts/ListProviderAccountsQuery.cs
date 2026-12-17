using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.ProviderIntegration.ListProviderAccounts;

public sealed record ListProviderAccountsQuery(Guid connectionId) : IRequest<UseCaseResult>;

public sealed record ProviderAccountResponse(string Id, string Name, string? Type, bool IsConnected, string? ConnectUrl, bool IsSelected);

public sealed record ProviderAccountListResponse(Guid ConnectionId, string ProviderCode, string? SelectedAccountId,
    IReadOnlyList<ProviderAccountResponse> Accounts);
