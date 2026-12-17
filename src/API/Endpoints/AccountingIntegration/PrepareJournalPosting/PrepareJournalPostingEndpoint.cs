using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.PrepareJournalPosting;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class PrepareJournalPostingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapPost("/journal-postings", async Task<IResult> (Guid connectionId, PrepareJournalPostingRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.PrepareJournalPosting.PrepareJournalPostingCommand(connectionId,
                new App.PrepareJournalPosting.PrepareJournalPostingRequest(request.FarmId, request.PeriodStart, request.PeriodEnd, request.Currency)),
                cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.FinanceWrite);
    }
}

public sealed record PrepareJournalPostingRequest(Guid FarmId, DateOnly PeriodStart, DateOnly PeriodEnd, string Currency);
