using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Production.TagCropZonePractice;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class TagCropZonePracticeEndpoint
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        api.MapPut("/crop-zones/{cropZoneId:guid}/practices/{category}", async Task<IResult> (
                Guid cropZoneId,
                string category,
                TagCropZonePracticeRequest request,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var command = new global::EdgIQ.MurimiOS.Application.Production.TagCropZonePractice.TagCropZonePracticeCommand(
                    cropZoneId,
                    category,
                    new global::EdgIQ.MurimiOS.Application.Production.TagCropZonePractice.TagCropZonePracticeRequest(
                        request.PracticeCode, request.Notes, request.AcceptSuggestion));
                return (await sender.Send(command, cancellationToken)).ToHttpResult();
            })
            .WithTags("Production")
            .RequireAuthorization(PlatformPermissions.ProductionWrite);
    }
}
