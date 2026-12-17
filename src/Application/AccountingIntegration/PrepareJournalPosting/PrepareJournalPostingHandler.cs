using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.PrepareJournalPosting;
using AccountingAccountMapping = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingAccountMapping;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalPostingStatus = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingStatus;
using AccountingJournalPostingTransaction = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingTransaction;
using CostAllocation = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocation;
using CostCentre = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentre;
using CurrencyCode = global::EdgIQ.MurimiOS.Domain.Common.CurrencyCode;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using FinanceTransaction = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceTransaction;

public sealed record PrepareJournalPostingRequest(Guid FarmId, DateOnly PeriodStart, DateOnly PeriodEnd, string Currency);

public sealed record PrepareJournalPostingCommand(Guid ConnectionId, PrepareJournalPostingRequest Request) : IRequest<UseCaseResult>;

/// <summary>
/// Builds a production-cost journal for one farm, currency and period from the expense transactions (and their
/// reversals) not yet held by another journal on this connection. Transactions imported from accounting are
/// excluded so the ledger never receives its own entries back. Unmapped cost centres or categories, a missing
/// clearing account, an inactive ledger account or an unsupported currency block the journal and are reported.
/// An earlier journal for an overlapping period that was never pushed is discarded and replaced.
/// </summary>
public sealed class PrepareJournalPostingHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IProviderAccessTokenSource tokens, IOrganisationScopeAccess scope, ITenantContext tenant, IRequestActorContext actor,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<PrepareJournalPostingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(PrepareJournalPostingCommand message, CancellationToken cancellationToken)
    {
        PrepareJournalPostingRequest request = message.Request;
        if (request.PeriodEnd < request.PeriodStart || request.PeriodEnd.DayNumber - request.PeriodStart.DayNumber > 366)
            return AccountingLedgerAccess.Error("journal_period_invalid", "The period must end on or after its start and span at most 367 days.", 400);
        string currency;
        try { currency = new CurrencyCode(request.Currency).Value; }
        catch (ArgumentException exception) { return AccountingLedgerAccess.Error("journal_currency_invalid", exception.Message, 400); }
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, message.ConnectionId, true, cancellationToken);
        if (ledger is null) return error!;
        if (!await scope.CanAccessFarmAsync(request.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        Guid connectionId = ledger.Connection.Id;

        AccountingJournalPosting[] stale = await db.AccountingJournalPostings.Where(x => x.ConnectionId == connectionId
                && x.FarmId == request.FarmId && x.Currency == currency
                && (x.Status == AccountingJournalPostingStatus.Prepared || x.Status == AccountingJournalPostingStatus.Approved)
                && x.PeriodStart <= request.PeriodEnd && x.PeriodEnd >= request.PeriodStart)
            .ToArrayAsync(cancellationToken);
        Guid[] staleIds = stale.Select(x => x.Id).ToArray();
        DateTimeOffset from = new(request.PeriodStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset to = new(request.PeriodEnd.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        FinanceTransaction[] transactions = await db.FinanceTransactions.AsNoTracking()
            .Where(x => x.FarmId == request.FarmId && x.Currency == currency && x.EntryType == FinanceEntryType.Expense
                && x.SourceType != FinanceSourceType.Accounting && x.OccurredAt >= from && x.OccurredAt < to
                && !db.AccountingJournalPostingTransactions.Any(claim => claim.ConnectionId == connectionId
                    && claim.TransactionId == x.Id && claim.ReleasedAt == null && !staleIds.Contains(claim.PostingId)))
            .OrderBy(x => x.OccurredAt).ThenBy(x => x.Id).ToArrayAsync(cancellationToken);
        if (transactions.Length == 0)
            return AccountingLedgerAccess.Error("journal_nothing_to_post", "No unposted production costs in this currency and period.", 422);

        Guid[] allocationSources = transactions.Select(x => x.Id).Concat(transactions.Where(x => x.ReversalOfId != null)
            .Select(x => x.ReversalOfId!.Value)).Distinct().ToArray();
        CostAllocation[] allocations = await db.CostAllocations.AsNoTracking().Where(x => allocationSources.Contains(x.TransactionId))
            .ToArrayAsync(cancellationToken);
        Guid[] centreIds = allocations.Select(x => x.CostCentreId).Distinct().ToArray();
        Dictionary<Guid, CostCentre> centres = await db.CostCentres.AsNoTracking().Where(x => centreIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        AccountingAccountMapping[] mappings = await db.AccountingAccountMappings.AsNoTracking()
            .Where(x => x.ConnectionId == connectionId).ToArrayAsync(cancellationToken);
        JournalPlan plan = JournalBuilder.Build(transactions, allocations, mappings, centres,
            $"MurimiOS {request.PeriodStart:yyyy-MM-dd} to {request.PeriodEnd:yyyy-MM-dd}");
        if (!plan.IsComplete)
            return UseCaseResults.UnprocessableEntity(new
            {
                code = "journal_mapping_incomplete",
                message = "Map every cost centre or category in this period, and the clearing account, before preparing the journal.",
                unmappedCostCentres = plan.UnmappedCostCentres,
                unmappedCategories = plan.UnmappedCategories,
                clearingAccountMissing = plan.ClearingAccountMissing
            });
        if (plan.Lines.Count == 0)
            return AccountingLedgerAccess.Error("journal_nothing_to_post", "The production costs in this period net to zero.", 422);

        try
        {
            (AccountingCompanyProfile company, IReadOnlyList<AccountingLedgerAccount> accounts) = await AccountingLedgerSessions.RunAsync(tokens, connectionId,
                async session => (await ledger.Client.GetCompanyAsync(session, cancellationToken), await ledger.Client.ListAccountsAsync(session, cancellationToken)),
                cancellationToken);
            UseCaseResult? refused = await LedgerCurrencyGate.CheckAsync(company, currency, plan.TotalDebit, request.PeriodEnd, db, cancellationToken);
            if (refused is not null) return refused;
            var active = accounts.Where(x => x.Active).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            string[] inactive = plan.Lines.Select(x => x.AccountId).Where(x => !active.Contains(x)).Distinct(StringComparer.Ordinal).ToArray();
            if (inactive.Length > 0)
                return UseCaseResults.UnprocessableEntity(new { code = "journal_account_inactive",
                    message = "Some mapped ledger accounts no longer exist or are inactive; remap them.", accounts = inactive });
        }
        catch (ProviderAdapterException exception) { return AccountingLedgerAccess.Failure(exception); }

        DateTimeOffset now = clock.GetUtcNow();
        if (stale.Length > 0)
        {
            AccountingJournalPostingTransaction[] staleClaims = await db.AccountingJournalPostingTransactions
                .Where(x => staleIds.Contains(x.PostingId) && x.ReleasedAt == null).ToArrayAsync(cancellationToken);
            foreach (AccountingJournalPostingTransaction claim in staleClaims) claim.Release(now);
            foreach (AccountingJournalPosting old in stale) old.Discard(now);
        }
        var posting = new AccountingJournalPosting(Guid.NewGuid(), connectionId, request.FarmId, ledger.Connection.ProviderCode,
            request.PeriodStart, request.PeriodEnd, currency, plan.TotalDebit, transactions.Length, now, actor.Subject);
        AccountingJournalPostingLine[] lines = plan.Lines.Select((line, index) => new AccountingJournalPostingLine(Guid.NewGuid(), posting.Id,
            index + 1, line.AccountId, line.AccountName, line.Side, line.Amount, line.Description, line.Source, line.CostCentreId, line.Category)).ToArray();
        db.AccountingJournalPostings.Add(posting);
        db.AccountingJournalPostingLines.AddRange(lines);
        db.AccountingJournalPostingTransactions.AddRange(transactions.Select(x =>
            new AccountingJournalPostingTransaction(Guid.NewGuid(), posting.Id, connectionId, x.Id, x.SignedAmount)));
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingJournalPosting), posting.Id, posting.FarmId, "JournalPrepared",
            "Accounting.JournalPrepared", new { posting.Id, posting.ConnectionId, posting.JournalNumber, posting.PeriodStart, posting.PeriodEnd,
                posting.Currency, posting.TotalDebit, posting.TransactionCount, discarded = staleIds }, now, context);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException) { return AccountingLedgerAccess.Error("journal_posting_conflict", "Another journal claimed some of these transactions; retry.", 409); }
        return UseCaseResults.Created($"/api/v1/integrations/accounting/connections/{connectionId}/journal-postings/{posting.Id}",
            JournalPostingResponse.From(posting, lines));
    }
}
