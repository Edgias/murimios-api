using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.ApproveJournalPosting;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;

public sealed record ApproveJournalPostingCommand(Guid ConnectionId, Guid PostingId) : IRequest<UseCaseResult>;

/// <summary>The explicit approval a journal needs before it can be pushed; nothing is ever pushed without it.</summary>
public sealed class ApproveJournalPostingHandler(IPlatformDbContext db, IOrganisationScopeAccess scope, ITenantContext tenant,
    IRequestActorContext actor, TimeProvider clock, UseCaseContext context) : IRequestHandler<ApproveJournalPostingCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ApproveJournalPostingCommand message, CancellationToken cancellationToken)
    {
        AccountingJournalPosting? posting = await db.AccountingJournalPostings
            .SingleOrDefaultAsync(x => x.Id == message.PostingId && x.ConnectionId == message.ConnectionId, cancellationToken);
        if (posting is null || !await scope.CanAccessFarmAsync(posting.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        DateTimeOffset now = clock.GetUtcNow();
        try { posting.Approve(now, actor.Subject); }
        catch (InvalidOperationException exception) { return AccountingLedgerAccess.Error("journal_posting_transition", exception.Message, 409); }
        AccountingLedgerAccess.AddEvent(db, tenant, actor, nameof(AccountingJournalPosting), posting.Id, posting.FarmId, "JournalApproved",
            "Accounting.JournalApproved", new { posting.Id, posting.ConnectionId, posting.JournalNumber, posting.TotalDebit, posting.Currency }, now, context);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException) { return AccountingLedgerAccess.Error("journal_posting_conflict", "The journal changed concurrently; reload it.", 409); }
        var lines = await db.AccountingJournalPostingLines.AsNoTracking().Where(x => x.PostingId == posting.Id).ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
    }
}
