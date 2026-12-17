using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.PushJournalPosting;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class PushJournalPostingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapPost("/journal-postings/{postingId:guid}/push", async Task<IResult> (Guid connectionId, Guid postingId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.PushJournalPosting.PushJournalPostingCommand(connectionId, postingId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.FinanceReconcile);
    }
}
