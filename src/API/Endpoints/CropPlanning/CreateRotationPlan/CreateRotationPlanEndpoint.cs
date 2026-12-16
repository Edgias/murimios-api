using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationPlan;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class CreateRotationPlanEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/farms/{farmId:guid}/rotation-plans", async Task<IResult> (Guid farmId, CreateRotationPlanRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationPlan.CreateRotationPlanCommand(farmId, new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationPlan.CreateRotationPlanRequest(
                    request.Id, request.Name, RotationPlanEntryInput.ToApplication(request.Entries))), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningWrite);
    }
}
