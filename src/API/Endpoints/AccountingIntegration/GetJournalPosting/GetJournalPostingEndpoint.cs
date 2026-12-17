using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.GetJournalPosting;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class GetJournalPostingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapGet("/journal-postings/{postingId:guid}", async Task<IResult> (Guid connectionId, Guid postingId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.GetJournalPosting.GetJournalPostingQuery(connectionId, postingId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.FinanceRead);
    }
}
