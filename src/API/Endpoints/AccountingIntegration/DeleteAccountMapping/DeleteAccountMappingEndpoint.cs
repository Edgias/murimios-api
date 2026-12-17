using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.DeleteAccountMapping;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class DeleteAccountMappingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapDelete("/mappings/{mappingId:guid}", async Task<IResult> (Guid connectionId, Guid mappingId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.DeleteAccountMapping.DeleteAccountMappingCommand(connectionId, mappingId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}
