using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Notification.Deliver;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;

namespace EdgIQ.MurimiOS.Worker;

/// <summary>
/// Runs the delivery use case for <c>Notification.DeliveryRequested</c> outbox messages inside a
/// tenant-scoped unit of work, so row-level security applies to the delivery records it updates.
/// </summary>
public sealed class NotificationDeliveryOutboxHandler(IServiceScopeFactory scopes, ILogger<NotificationDeliveryOutboxHandler> logger) : IOutboxMessageHandler
{
    public bool CanHandle(string messageType) => string.Equals(messageType, NotificationDeliveryRequests.OutboxType, StringComparison.Ordinal);

    public async Task HandleAsync(OutboxEnvelope message, OutboxHandlingContext context, CancellationToken cancellationToken)
    {
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkerTenantContext>().Resolve(message.TenantId);
        var handler = scope.ServiceProvider.GetRequiredService<IRequestHandler<DeliverCommand, DeliverResult>>();
        DeliverResult result = await handler.Handle(
            new DeliverCommand(message.Payload, message.Attempt, context.MaximumAttempts, context.RetryAt), cancellationToken);
        if (result.Outcome == DeliverOutcome.Missing)
            logger.LogWarning("Notification delivery {DeliveryId} for outbox message {MessageId} was not found; nothing was sent.", result.DeliveryId, message.Id);
        else
            logger.LogInformation("Notification delivery {DeliveryId} finished with {Outcome} on attempt {Attempt}.", result.DeliveryId, result.Outcome, message.Attempt);
    }
}
