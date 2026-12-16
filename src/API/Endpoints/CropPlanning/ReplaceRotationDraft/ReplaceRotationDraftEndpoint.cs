using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ReplaceRotationDraft;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ReplaceRotationDraftEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPut("/rotation-plans/{planId:guid}/draft", async Task<IResult> (Guid planId, ReplaceRotationDraftRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.ReplaceRotationDraft.ReplaceRotationDraftCommand(planId, new global::EdgIQ.MurimiOS.Application.CropPlanning.ReplaceRotationDraft.ReplaceRotationDraftRequest(
                    request.Name, RotationPlanEntryInput.ToApplication(request.Entries))), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningWrite);
    }
}
