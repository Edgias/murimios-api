using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Notification.Deliver;
using NotificationDelivery = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDelivery;

public sealed class DeliverHandler(
    IPlatformDbContext db,
    IEnumerable<INotificationChannel> channels,
    INotificationPayloadProtector protector,
    TimeProvider clock) : IRequestHandler<DeliverCommand, DeliverResult>
{
    public async Task<DeliverResult> Handle(DeliverCommand message, CancellationToken cancellationToken)
    {
        NotificationDeliveryOutboxPayload payload = NotificationDeliveryRequests.ReadOutboxPayload(message.OutboxPayload);
        NotificationDelivery? delivery = await db.NotificationDeliveries.SingleOrDefaultAsync(x => x.Id == payload.DeliveryId, cancellationToken);
        if (delivery is null) return new(payload.DeliveryId, DeliverOutcome.Missing);
        // At-least-once outbox redelivery must not send a message twice once it has been recorded as sent.
        if (delivery.IsFinal) return new(delivery.Id, DeliverOutcome.AlreadyFinal);

        NotificationMessage? notification = null;
        try
        {
            notification = NotificationDeliveryRequests.ReadEnvelope(protector, payload.Envelope).ToMessage();
            INotificationChannel channel = channels.FirstOrDefault(x => string.Equals(x.Name, delivery.Channel, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"No notification channel is registered for '{delivery.Channel}'.");
            await channel.SendAsync(notification, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            string error = $"{exception.GetType().Name}: {exception.Message}";
            if (notification is not null) error = notification.Redact(error);
            db.NotificationDeliveryEvents.Add(delivery.RecordFailure(message.Attempt, message.MaximumAttempts, error, clock.GetUtcNow(), message.RetryAt));
            await db.SaveChangesAsync(cancellationToken);
            throw new NotificationDeliveryFailedException($"Notification delivery {delivery.Id} failed: {error}");
        }

        db.NotificationDeliveryEvents.Add(delivery.RecordSent(message.Attempt, clock.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
        return new(delivery.Id, DeliverOutcome.Sent);
    }
}
