using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationRevision;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class CreateRotationRevisionEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/rotation-plans/{planId:guid}/revisions", async Task<IResult> (Guid planId, CreateRotationRevisionRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRevision.CreateRotationRevisionCommand(planId, new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRevision.CreateRotationRevisionRequest(
                    request.Id, request.Name)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningWrite);
    }
}
