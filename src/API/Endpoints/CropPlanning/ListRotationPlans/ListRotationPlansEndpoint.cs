using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ListRotationPlans;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListRotationPlansEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapGet("/farms/{farmId:guid}/rotation-plans", async Task<IResult> (Guid farmId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.ListRotationPlans.ListRotationPlansQuery(farmId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningRead);
    }
}
