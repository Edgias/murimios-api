using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.RetireRotationRule;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class RetireRotationRuleEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/rotation-rules/{ruleId:guid}/retire", async Task<IResult> (Guid ruleId, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.RetireRotationRule.RetireRotationRuleCommand(ruleId), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningApprove);
    }
}
