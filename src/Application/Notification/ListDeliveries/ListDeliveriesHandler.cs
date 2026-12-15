using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Notification.ListDeliveries;
using NotificationDelivery = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDelivery;

public sealed class ListDeliveriesHandler(IPlatformDbContext db) : IRequestHandler<ListDeliveriesQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListDeliveriesQuery message, CancellationToken cancellationToken)
    {
        if (message.status is { } requested && !Enum.IsDefined(requested))
            return UseCaseResults.BadRequest(new { code = "notification_delivery_status_invalid", message = "Unknown delivery status." });
        int pageSize = Math.Clamp(message.limit ?? 50, 1, 200);
        IQueryable<NotificationDelivery> query = db.NotificationDeliveries;
        if (message.status is { } status) query = query.Where(x => x.Status == status);
        NotificationDeliveryResponse[] deliveries = await query
            .OrderByDescending(x => x.RequestedAt)
            .ThenByDescending(x => x.Id)
            .Take(pageSize)
            .Select(x => new NotificationDeliveryResponse(x.Id, x.Channel, x.Category, x.TemplateKey, x.RecipientHash,
                x.NotificationId, x.SubjectType, x.SubjectId, x.Status, x.Attempts, x.LastError, x.RequestedAt,
                x.LastAttemptAt, x.NextAttemptAt, x.SentAt, x.DeadLetteredAt))
            .ToArrayAsync(cancellationToken);
        return UseCaseResults.Ok(deliveries);
    }
}
