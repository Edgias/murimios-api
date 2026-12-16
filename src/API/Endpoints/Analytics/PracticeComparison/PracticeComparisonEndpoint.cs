using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Analytics.PracticeComparison;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class PracticeComparisonEndpoint
{
    internal static void Map(IEndpointRouteBuilder analytics)
    {
        analytics.MapGet("/comparisons/practices", async Task<IResult> (
                string metricCode,
                string category,
                DateOnly from,
                DateOnly to,
                Guid? farmId,
                string? crop,
                int? minimumCropZones,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var query = new global::EdgIQ.MurimiOS.Application.Analytics.PracticeComparison.PracticeComparisonQuery(
                    metricCode, category, from, to, farmId, crop, minimumCropZones);
                return (await sender.Send(query, cancellationToken)).ToHttpResult();
            })
            .RequireAuthorization(PlatformPermissions.AnalyticsRead);
    }
}
