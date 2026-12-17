using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.ReverseJournalPosting;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ReverseJournalPostingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapPost("/journal-postings/{postingId:guid}/reverse", async Task<IResult> (Guid connectionId, Guid postingId, ReverseJournalPostingRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ReverseJournalPosting.ReverseJournalPostingCommand(connectionId, postingId,
                new App.ReverseJournalPosting.ReverseJournalPostingRequest(request.Reason)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.FinanceReconcile);
    }
}

public sealed record ReverseJournalPostingRequest(string Reason);
