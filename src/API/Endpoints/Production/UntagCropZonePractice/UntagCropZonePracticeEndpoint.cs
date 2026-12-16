using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Production.UntagCropZonePractice;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class UntagCropZonePracticeEndpoint
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        api.MapDelete("/crop-zones/{cropZoneId:guid}/practices/{category}", async Task<IResult> (
                Guid cropZoneId,
                string category,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var command = new global::EdgIQ.MurimiOS.Application.Production.UntagCropZonePractice.UntagCropZonePracticeCommand(
                    cropZoneId, category);
                return (await sender.Send(command, cancellationToken)).ToHttpResult();
            })
            .WithTags("Production")
            .RequireAuthorization(PlatformPermissions.ProductionWrite);
    }
}
