using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.GetJournalPosting;
using AccountingJournalPosting = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPosting;

public sealed record GetJournalPostingQuery(Guid ConnectionId, Guid PostingId) : IRequest<UseCaseResult>;

public sealed class GetJournalPostingHandler(IPlatformDbContext db, IOrganisationScopeAccess scope) : IRequestHandler<GetJournalPostingQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(GetJournalPostingQuery message, CancellationToken cancellationToken)
    {
        AccountingJournalPosting? posting = await db.AccountingJournalPostings.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == message.PostingId && x.ConnectionId == message.ConnectionId, cancellationToken);
        if (posting is null || !await scope.CanAccessFarmAsync(posting.FarmId, cancellationToken)) return UseCaseResults.NotFound();
        var lines = await db.AccountingJournalPostingLines.AsNoTracking().Where(x => x.PostingId == posting.Id).ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(JournalPostingResponse.From(posting, lines));
    }
}
