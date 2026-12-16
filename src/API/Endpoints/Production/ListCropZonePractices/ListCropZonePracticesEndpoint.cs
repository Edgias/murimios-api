using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Production.ListCropZonePractices;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListCropZonePracticesEndpoint
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/crop-zones/{cropZoneId:guid}/practices", async Task<IResult> (
                Guid cropZoneId,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var query = new global::EdgIQ.MurimiOS.Application.Production.ListCropZonePractices.ListCropZonePracticesQuery(cropZoneId);
                return (await sender.Send(query, cancellationToken)).ToHttpResult();
            })
            .WithTags("Production")
            .RequireAuthorization(PlatformPermissions.ProductionRead);
    }
}
