using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationRule;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class CreateRotationRuleEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapPost("/rotation-rules", async Task<IResult> (CreateRotationRuleRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRule.CreateRotationRuleCommand(new global::EdgIQ.MurimiOS.Application.CropPlanning.CreateRotationRule.CreateRotationRuleRequest(
                    request.RuleId, request.Name, request.Kind, request.Severity, request.SubjectType, request.Subject,
                    request.FollowingSubjectType, request.FollowingSubject, request.Seasons, request.Notes)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningApprove);
    }
}
