using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ListRotationRules;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListRotationRulesEndpoint
{
    internal static void Map(IEndpointRouteBuilder planning)
    {
        planning.MapGet("/rotation-rules", async Task<IResult> (bool? includeHistory, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
                (await sender.Send(new global::EdgIQ.MurimiOS.Application.CropPlanning.ListRotationRules.ListRotationRulesQuery(includeHistory ?? false), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.PlanningRead);
    }
}
