using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.ListAccountMappings;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListAccountMappingsEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapGet("/mappings", async Task<IResult> (Guid connectionId, Guid? farmId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ListAccountMappings.ListAccountMappingsQuery(connectionId, farmId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.IntegrationsRead);
    }
}
