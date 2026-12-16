using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.EvaluateRotationPlan;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class EvaluateRotationPlanEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapGet("/rotation-plans/{planId:guid}/evaluation", async Task<IResult> (Guid planId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.EvaluateRotationPlan.EvaluateRotationPlanQuery(planId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningRead);
    }
}
