using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Messaging;

namespace EdgIQ.MurimiOS.Worker;

/// <summary>
/// Processes a stored payment webhook event (<see cref="PaymentOutbox.WebhookEventReceived"/>) in the owning
/// tenant's scope. A failure is retried by the outbox; an event that was already applied is skipped.
/// </summary>
public sealed class PaymentWebhookOutboxHandler(IServiceScopeFactory scopes, ILogger<PaymentWebhookOutboxHandler> logger) : IOutboxMessageHandler
{
    public bool CanHandle(string messageType) => string.Equals(messageType, PaymentOutbox.WebhookEventReceived, StringComparison.Ordinal);

    public async Task HandleAsync(OutboxEnvelope message, OutboxHandlingContext context, CancellationToken cancellationToken)
    {
        PaymentWebhookOutboxPayload payload = PaymentEventJson.DeserializeOutbox(message.Payload);
        await using AsyncServiceScope scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<WorkerTenantContext>().Resolve(message.TenantId);
        var handler = scope.ServiceProvider.GetRequiredService<IRequestHandler<ProcessWebhookEventCommand, ProcessWebhookEventResult>>();
        ProcessWebhookEventResult result = await handler.Handle(new ProcessWebhookEventCommand(payload.EventRecordId), cancellationToken);
        if (result.Outcome == ProcessWebhookEventOutcome.Missing)
            logger.LogWarning("Payment event record {EventRecordId} for outbox message {MessageId} was not found.", payload.EventRecordId, message.Id);
    }
}
