using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.ReverseJournalPosting;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalPostingStatus = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingStatus;
using AccountingJournalPostingTransaction = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingTransaction;

public sealed record ReverseJournalPostingRequest(string Reason);

public sealed record ReverseJournalPostingCommand(Guid ConnectionId, Guid PostingId, ReverseJournalPostingRequest Request) : IRequest<UseCaseResult>;

/// <summary>
/// Undoes a posted journal by posting a reversing journal (every line on the opposite side, same date and
/// currency); the original stays in the ledger. The journal's transactions are released and can be posted again.
/// </summary>
public sealed class ReverseJournalPostingHandler(IPlatformDbContext db, IEnumerable<IAccountingLedgerClient> clients,
    IProviderAccessTokenSource tokens, IOrganisationScopeAccess scope, ITenantContext tenant, IRequestActorContext actor,
    TimeProvider clock, UseCaseContext context) : IRequestHandler<ReverseJournalPostingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ReverseJournalPostingCommand message, CancellationToken cancellationToken)
    {
        string reason = message.Request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > 1_000) return AccountingLedgerAccess.Error("journal_reversal_reason_required", "A reversal reason (up to 1000 characters) is required.", 400);
        AccountingJournalPosting? posting = await db.AccountingJournalPostings
            .SingleOrDefaultAsync(x => x.Id == message.PostingId && x.ConnectionId == message.ConnectionId, cancellationToken);
        if (posting is null || !await scope.CanAccessFarmAsync(posting.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        AccountingJournalPostingLine[] lines = await db.AccountingJournalPostingLines.AsNoTracking()
            .Where(x => x.PostingId == posting.Id).ToArrayAsync(cancellationToken);
        if (posting.Status == AccountingJournalPostingStatus.Reversed) return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
        if (posting.Status != AccountingJournalPostingStatus.Posted)
            return AccountingLedgerAccess.Error("journal_posting_not_posted", "Only a posted journal can be reversed.", 409);
        (LedgerConnection? ledger, UseCaseResult? error) = await AccountingLedgerAccess.FindAsync(db, clients, posting.ConnectionId, true, cancellationToken);
        if (ledger is null) return error!;

        AccountingJournalReceipt receipt;
        try
        {
            AccountingCompanyProfile company = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => ledger.Client.GetCompanyAsync(session, cancellationToken), cancellationToken);
            (receipt, _) = await AccountingLedgerSessions.RunAsync(tokens, ledger.Connection.Id,
                session => JournalPublisher.PublishAsync(ledger.Client, session, posting.ReversalJournalNumber, posting.PeriodEnd, posting.Currency,
                    company.MultiCurrencyEnabled, $"Reverses MurimiOS journal {posting.JournalNumber}: {reason}", lines, true, cancellationToken),
                cancellationToken);
        }
        catch (ProviderAdapterException exception)
        {
            posting.RecordFailure(exception.Code, exception.Message);
            try { await db.SaveChangesAsync(cancellationToken); } catch (DbUpdateConcurrencyException) { }
            return AccountingLedgerAccess.Failure(exception);
        }

        DateTimeOffset now = clock.GetUtcNow();
        posting.MarkReversed(receipt.ExternalId, reason, now, actor.Subject);
        AccountingJournalPostingTransaction[] claims = await db.AccountingJournalPostingTransactions
            .Where(x => x.PostingId == posting.Id && x.ReleasedAt == null).ToArrayAsync(cancellationToken);
        foreach (AccountingJournalPostingTransaction claim in claims) claim.Release(now);
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingJournalPosting), posting.Id, posting.FarmId, "JournalReversed",
            "Accounting.JournalReversed", new { posting.Id, posting.ConnectionId, posting.JournalNumber, posting.ReversalJournalNumber,
                posting.ReversalExternalJournalId, reason }, now, context);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return AccountingLedgerAccess.Error("journal_posting_conflict", "The journal changed concurrently; reload it.", 409); }
        return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
    }
}
