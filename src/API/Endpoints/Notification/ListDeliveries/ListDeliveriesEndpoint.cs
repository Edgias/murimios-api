using EdgIQ.MurimiOS.API.Infrastructure;

namespace EdgIQ.MurimiOS.API.Endpoints.Notification.ListDeliveries;
using NotificationDeliveryStatus = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDeliveryStatus;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

internal static class ListDeliveriesEndpoint
{
    internal static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/notification-deliveries", async Task<IResult> (NotificationDeliveryStatus? status, int? limit, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) => (await sender.Send(new global::EdgIQ.MurimiOS.Application.Notification.ListDeliveries.ListDeliveriesQuery(status, limit), cancellationToken)).ToHttpResult())
            .WithTags("Notifications")
            .RequireAuthorization(PlatformPermissions.NotificationsManage);
    }
}
