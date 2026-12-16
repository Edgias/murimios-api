using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ReviseRotationRule;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ReviseRotationRuleEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/rotation-rules/{ruleId:guid}/versions", async Task<IResult> (Guid ruleId, ReviseRotationRuleRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.ReviseRotationRule.ReviseRotationRuleCommand(ruleId, new global::EdgIQ.MurimiOS.Application.CropPlanning.ReviseRotationRule.ReviseRotationRuleRequest(
                    request.Name, request.Kind, request.Severity, request.SubjectType, request.Subject,
                    request.FollowingSubjectType, request.FollowingSubject, request.Seasons, request.Notes)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningApprove);
    }
}
