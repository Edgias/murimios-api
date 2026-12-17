using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.Payments.ReceiveWebhook;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ReceiveWebhookCommand(string Provider, string Body, IReadOnlyDictionary<string, string> Headers) : IRequest<UseCaseResult>;

/// <summary>
/// Verifies a provider webhook, stores the neutral event under the tenant that owns the provider customer and
/// queues it on the outbox in the same transaction. Processing happens in the Worker, so a redelivery or a
/// processing failure is retried safely. Rejected deliveries are written as account-level security events.
/// </summary>
public sealed class ReceiveWebhookHandler(IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, UseCaseContext context, TimeProvider time, ILogger<ReceiveWebhookHandler> logger)
    : IRequestHandler<ReceiveWebhookCommand, UseCaseResult>
{
    public const string RejectedEventType = "PaymentWebhookRejected";

    public async Task<UseCaseResult> Handle(ReceiveWebhookCommand message, CancellationToken cancellationToken)
    {
        // Dispatched by provider key to the matching registered adapter; an unknown key is rejected.
        IPaymentProvider? provider = providers.Find(message.Provider);
        if (provider is null)
            return UseCaseResults.NotFound(new { code = "payment_provider_unknown", message = "No such payment provider is configured." });

        DateTimeOffset now = time.GetUtcNow();
        var headers = new Dictionary<string, string>(message.Headers, StringComparer.OrdinalIgnoreCase);
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(new PaymentWebhookDelivery(message.Body, headers, now), cancellationToken);
        if (result.IsRejected)
        {
            logger.LogWarning("Rejected a {Provider} payment webhook: {Reason}", provider.Name, result.RejectionReason);
            await AccountSecurityLog.RecordAsync(db, tenant, routing, context, RejectedEventType, SecurityEventOutcome.Rejected, null,
                new { provider = provider.Name, reason = result.RejectionReason }, cancellationToken);
            return UseCaseResults.Json(new { code = "webhook_signature_invalid", message = "The webhook signature could not be verified." }, statusCode: 400);
        }
        if (!result.IsAccepted)
        {
            logger.LogDebug("Ignored {Provider} webhook {EventId} of type {EventType}.", provider.Name, result.EventId, result.ProviderEventType);
            return UseCaseResults.Ok(new { received = true, ignored = true });
        }

        PaymentProviderEvent paymentEvent = result.Event!;
        using IDisposable control = routing.EnterControlPlane();
        if (await PaymentDirectory.EventExistsAsync(db, provider.Name, paymentEvent.EventId, cancellationToken))
            return UseCaseResults.Ok(new { received = true, duplicate = true });

        Guid? owner = await PaymentDirectory.ResolveTenantAsync(db, provider.Name, paymentEvent.CustomerReference,
            paymentEvent.SubscriptionReference, cancellationToken);
        // Unmatched events are kept under the reserved account tenant for the operator; they are never processed.
        tenant.Resolve(owner ?? AccountTenant.Id);
        var record = new PaymentWebhookEvent(Guid.NewGuid(), provider.Name, paymentEvent.EventId, paymentEvent.Type,
            paymentEvent.ProviderEventType, paymentEvent.OccurredAt, now, PaymentEventJson.Serialize(paymentEvent), owner is not null);
        db.PaymentWebhookEvents.Add(record);
        if (owner is { } tenantId)
            db.OutboxMessages.Add(new OutboxMessage(Guid.NewGuid(), tenantId, PaymentOutbox.WebhookEventReceived,
                PaymentEventJson.SerializeOutbox(new PaymentWebhookOutboxPayload(record.Id)), now));
        else
            logger.LogWarning("{Provider} webhook {EventId} ({EventType}) matches no tenant billing account; stored unmatched.",
                provider.Name, paymentEvent.EventId, paymentEvent.ProviderEventType);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // A concurrent redelivery may have stored it first; anything else is a real failure.
            if (!await PaymentDirectory.EventExistsAsync(db, provider.Name, paymentEvent.EventId, cancellationToken)) throw;
            return UseCaseResults.Ok(new { received = true, duplicate = true });
        }
        return UseCaseResults.Ok(new { received = true, matched = owner is not null });
    }
}
