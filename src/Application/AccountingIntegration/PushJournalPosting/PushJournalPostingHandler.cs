using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.PushJournalPosting;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalPostingStatus = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingStatus;

public sealed record PushJournalPostingCommand(Guid ConnectionId, Guid PostingId) : IRequest<UseCaseResult>;

/// <summary>
/// Posts an approved journal to the ledger. Pushing a journal that is already posted returns it unchanged, and the
/// ledger is checked for the journal number before any create, so a push can be repeated safely.
/// </summary>
public sealed class PushJournalPostingHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IProviderAccessTokenSource tokens, IOrganisationScopeAccess scope, ITenantContext tenant, IRequestActorContext actor,
    TimeProvider clock, UseCaseContext context, ILogger<PushJournalPostingHandler> logger) : IRequestHandler<PushJournalPostingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(PushJournalPostingCommand message, CancellationToken cancellationToken)
    {
        AccountingJournalPosting? posting = await db.AccountingJournalPostings
            .SingleOrDefaultAsync(x => x.Id == message.PostingId && x.ConnectionId == message.ConnectionId, cancellationToken);
        if (posting is null || !await scope.CanAccessFarmAsync(posting.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        AccountingJournalPostingLine[] lines = await db.AccountingJournalPostingLines.AsNoTracking()
            .Where(x => x.PostingId == posting.Id).ToArrayAsync(cancellationToken);
        if (posting.Status == AccountingJournalPostingStatus.Posted) return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
        if (posting.Status != AccountingJournalPostingStatus.Approved)
            return AccountingLedgerAccess.Error("journal_posting_not_approved", "Only an approved journal can be pushed; approve it first.", 409);
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, posting.ConnectionId, true, cancellationToken);
        if (ledger is null) return error!;

        AccountingJournalReceipt receipt; bool created;
        try
        {
            AccountingCompanyProfile company = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => ledger.Client.GetCompanyAsync(session, cancellationToken), cancellationToken);
            UseCaseResult? refused = await LedgerCurrencyGate.CheckAsync(company, posting.Currency, posting.TotalDebit, posting.PeriodEnd, db, cancellationToken);
            if (refused is not null) return refused;
            (receipt, created) = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => JournalPublisher.PublishAsync(ledger.Client, session, posting.JournalNumber, posting.PeriodEnd, posting.Currency,
                    company.MultiCurrencyEnabled, $"MurimiOS production costs {posting.PeriodStart:yyyy-MM-dd} to {posting.PeriodEnd:yyyy-MM-dd} (journal {posting.Id})",
                    lines, false, cancellationToken), cancellationToken);
        }
        catch (ProviderAdapterException exception)
        {
            posting.RecordFailure(exception.Code, exception.Message);
            await SaveIgnoringConflictAsync(cancellationToken);
            return AccountingLedgerAccess.Failure(exception);
        }

        DateTimeOffset now = clock.GetUtcNow();
        posting.MarkPosted(receipt.ExternalId, now, actor.Subject);
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingJournalPosting), posting.Id, posting.FarmId, "JournalPosted",
            "Accounting.JournalPosted", new { posting.Id, posting.ConnectionId, posting.JournalNumber, posting.ExternalJournalId,
                posting.TotalDebit, posting.Currency, alreadyInLedger = !created }, now, context);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent push recorded the same ledger journal first.
            AccountingJournalPosting current = await db.AccountingJournalPostings.AsNoTracking().SingleAsync(x => x.Id == posting.Id, cancellationToken);
            return current.Status == AccountingJournalPostingStatus.Posted
                ? UseCaseResults.Ok(JournalPostingResponse.From(current, lines))
                : AccountingLedgerAccess.Error("journal_posting_conflict", "The journal changed concurrently; reload it.", 409);
        }
        logger.LogInformation("Journal {PostingId} posted to {Provider} as {ExternalJournalId} (created {Created}).",
            posting.Id, posting.ProviderCode, receipt.ExternalId, created);
        return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
    }

    private async Task SaveIgnoringConflictAsync(CancellationToken cancellationToken)
    {
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { }
    }
}
