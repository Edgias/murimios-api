using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ApproveRotationPlan;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ApproveRotationPlanEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/rotation-plans/{planId:guid}/approve", async Task<IResult> (Guid planId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.ApproveRotationPlan.ApproveRotationPlanCommand(planId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningApprove);
    }
}
