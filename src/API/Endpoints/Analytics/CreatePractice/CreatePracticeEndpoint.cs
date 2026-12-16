using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Analytics.CreatePractice;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class CreatePracticeEndpoint
{
    internal static void Map(IEndpointRouteBuilder analytics)
    {
        analytics.MapPost("/practices", async Task<IResult> (
                CreatePracticeRequest request,
                EdgIQ.Dispatcher.ISender sender,
                CancellationToken cancellationToken) =>
            {
                var command = new global::EdgIQ.MurimiOS.Application.Analytics.CreatePractice.CreatePracticeCommand(
                    new global::EdgIQ.MurimiOS.Application.Analytics.CreatePractice.CreatePracticeRequest(
                        request.Id, request.Category, request.Code, request.Name, request.Description));
                return (await sender.Send(command, cancellationToken)).ToHttpResult();
            })
            .RequireAuthorization(PlatformPermissions.AnalyticsManage);
    }
}
