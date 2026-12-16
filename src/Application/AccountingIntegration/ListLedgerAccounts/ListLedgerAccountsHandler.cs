using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.ListLedgerAccounts;

public sealed record ListLedgerAccountsQuery(Guid ConnectionId) : IRequest<UseCaseResult>;

/// <summary>Reads the live chart of accounts of the connected ledger, for choosing mapping targets.</summary>
public sealed class ListLedgerAccountsHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IProviderAccessTokenSource tokens) : IRequestHandler<ListLedgerAccountsQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListLedgerAccountsQuery message, CancellationToken cancellationToken)
    {
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, message.ConnectionId, true, cancellationToken);
        if (ledger is null) return error!;
        try
        {
            IReadOnlyList<AccountingLedgerAccount> accounts = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => ledger.Client.ListAccountsAsync(session, cancellationToken), cancellationToken);
            return UseCaseResults.Ok(accounts.Select(x => new LedgerAccountResponse(x.Id, x.Name, x.Number, x.Classification,
                x.AccountType, x.Currency, x.Active)).ToArray());
        }
        catch (ProviderAdapterException exception) { return AccountingLedgerAccess.Failure(exception); }
    }
}
