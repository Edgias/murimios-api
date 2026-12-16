using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.AccountingIntegration;

namespace EdgIQ.MurimiOS.API.Endpoints.AccountingIntegration.SaveAccountMapping;
using AccountingMappingKind = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingMappingKind;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class SaveAccountMappingEndpoint
{
    internal static void Map(IEndpointRouteBuilder ledger)
    {
        ledger.MapPut("/mappings", async Task<IResult> (Guid connectionId, SaveAccountMappingRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.SaveAccountMapping.SaveAccountMappingCommand(connectionId,
                new App.SaveAccountMapping.SaveAccountMappingRequest(request.Kind, request.CostCentreId, request.Category, request.ExternalAccountId)),
                cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.IntegrationsManage);
    }
}

public sealed record SaveAccountMappingRequest(AccountingMappingKind Kind, Guid? CostCentreId, string? Category, string ExternalAccountId);
