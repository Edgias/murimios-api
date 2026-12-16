using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.ApproveJournalPosting;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ApproveJournalPostingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapPost("/journal-postings/{postingId:guid}/approve", async Task<IResult> (Guid connectionId, Guid postingId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ApproveJournalPosting.ApproveJournalPostingCommand(connectionId, postingId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.FinanceReconcile);
    }
}
