using EdgIQ.MurimiOS.API.Infrastructure;
using EdgIQ.MurimiOS.Domain.TenantMembership;
namespace EdgIQ.MurimiOS.API.Endpoints.RegionalFoundation.GetMarketProfiles;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;
internal static class GetMarketProfilesEndpoint
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/reference-data/market-profiles", async Task<IResult> (string? locale, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.RegionalFoundation.GetMarketProfiles.GetMarketProfilesQuery(locale), cancellationToken)).ToHttpResult())
            .WithTags("Reference data")
            .RequireAuthorization(PlatformPermissions.ReferenceDataRead);
    }
}
