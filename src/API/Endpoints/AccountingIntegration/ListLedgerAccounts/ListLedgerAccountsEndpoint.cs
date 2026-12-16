using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.ListLedgerAccounts;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListLedgerAccountsEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapGet("/accounts", async Task<IResult> (Guid connectionId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ListLedgerAccounts.ListLedgerAccountsQuery(connectionId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}
