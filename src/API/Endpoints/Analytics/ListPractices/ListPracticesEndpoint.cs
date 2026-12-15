using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Analytics.ListPractices;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListPracticesEndpoint
{
    internal static void Map(IEndpointRouteBuilder analytics)
    {
        analytics.MapGet("/practices", async Task<IResult> (
                string? category,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var query = new global::EdgIQ.MurimiOS.Application.Analytics.ListPractices.ListPracticesQuery(category);
                return (await sender.Send(query, cancellationToken)).ToHttpResult();
            })
            .RequireAuthorization(PlatformPermissions.AnalyticsRead);
    }
}
