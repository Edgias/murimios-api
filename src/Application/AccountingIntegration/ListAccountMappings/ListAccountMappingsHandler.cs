using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.ListAccountMappings;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;

public sealed record ListAccountMappingsQuery(Guid ConnectionId, Guid? FarmId) : IRequest<UseCaseResult>;

public sealed record UnmappedCostCentreResponse(Guid Id, Guid FarmId, string Code, string Name);

/// <summary>
/// Mappings plus what is still unmapped: active cost centres and expense categories that a journal would need,
/// whether the balancing (clearing) account is set, and ledger accounts that appeared in pulled statement lines
/// without any mapping pointing at them.
/// </summary>
public sealed record AccountMappingsResponse(IReadOnlyList<AccountMappingResponse> Mappings, bool ClearingAccountMapped,
    IReadOnlyList<UnmappedCostCentreResponse> UnmappedCostCentres, IReadOnlyList<string> UnmappedCategories,
    IReadOnlyList<string> UnmappedImportedAccounts);

public sealed class ListAccountMappingsHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IOrganisationScopeAccess scope) : IRequestHandler<ListAccountMappingsQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListAccountMappingsQuery message, CancellationToken cancellationToken)
    {
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, message.ConnectionId, false, cancellationToken);
        if (ledger is null) return error!;
        if (message.FarmId is { } requested && !await scope.CanAccessFarmAsync(requested, cancellationToken)) return UseCaseResults.NotFound();
        ResolvedOrganisationScope resolved = await scope.ResolveAsync(cancellationToken);
        Guid[]? farms = message.FarmId is { } farm ? [farm] : resolved.IsUnrestricted ? null : resolved.FarmIds?.ToArray() ?? [];

        AccountingAccountMapping[] mappings = await db.AccountingAccountMappings.AsNoTracking()
            .Where(x => x.ConnectionId == message.ConnectionId).OrderBy(x => x.Kind).ThenBy(x => x.MappingKey).ToArrayAsync(cancellationToken);
        var mappedCentres = mappings.Where(x => x.CostCentreId is not null).Select(x => x.CostCentreId!.Value).ToHashSet();
        var mappedCategories = mappings.Where(x => x.Category is not null).Select(x => x.Category!).ToHashSet(StringComparer.Ordinal);
        var mappedAccounts = mappings.Select(x => x.ExternalAccountId).ToHashSet(StringComparer.Ordinal);

        var centres = await db.CostCentres.AsNoTracking().Where(x => x.IsActive && (farms == null || farms.Contains(x.FarmId)))
            .OrderBy(x => x.Code).Select(x => new UnmappedCostCentreResponse(x.Id, x.FarmId, x.Code, x.Name)).ToArrayAsync(cancellationToken);
        string[] categories = await db.FinanceTransactions.AsNoTracking()
            .Where(x => x.EntryType == FinanceEntryType.Expense && x.SourceType != FinanceSourceType.Accounting
                && (farms == null || farms.Contains(x.FarmId)))
            .Select(x => x.Category).Distinct().ToArrayAsync(cancellationToken);
        string provider = ledger.Connection.ProviderCode;
        string[] importedAccounts = await db.AccountingStatementLines.AsNoTracking()
            .Where(line => db.AccountingImportBatches.Any(batch => batch.Id == line.BatchId && batch.Provider == provider
                && (farms == null || farms.Contains(batch.FarmId))))
            .Select(x => x.AccountCode).Distinct().ToArrayAsync(cancellationToken);

        return UseCaseResults.Ok(new AccountMappingsResponse(
            mappings.Select(AccountMappingResponse.From).ToArray(),
            mappings.Any(x => x.Kind == AccountingMappingKind.Clearing),
            centres.Where(x => !mappedCentres.Contains(x.Id)).ToArray(),
            categories.Select(AccountingAccountMapping.NormalizeCategory).Distinct(StringComparer.Ordinal)
                .Where(x => !mappedCategories.Contains(x)).Order(StringComparer.Ordinal).ToArray(),
            importedAccounts.Where(x => !mappedAccounts.Contains(x)).Order(StringComparer.Ordinal).ToArray()));
    }
}
