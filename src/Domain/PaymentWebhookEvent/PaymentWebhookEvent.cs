namespace EdgIQ.MurimiOS.Domain.PaymentWebhookEvent;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

/// <summary>Kinds of provider-neutral payment events MurimiOS acts on.</summary>
public enum PaymentEventType
{
    PaymentSucceeded = 1,
    PaymentFailed = 2,
    SubscriptionUpdated = 3,
    SubscriptionCancelled = 4,
    InvoiceFinalised = 5,
    DisputeOpened = 6,
    /// <summary>A pay-by-approval payment request changed state (task 28).</summary>
    PaymentRequestUpdated = 7
}

public enum PaymentWebhookEventStatus
{
    /// <summary>Verified, stored and queued for processing.</summary>
    Received = 1,
    Processed = 2,
    /// <summary>Processed but deliberately not applied (stale, duplicate state, unknown plan).</summary>
    Ignored = 3,
    /// <summary>Verified but no tenant owns the provider customer; kept for the operator, never processed.</summary>
    Unmatched = 4
}

/// <summary>
/// A verified payment-provider webhook, stored before it is processed. The provider event id is unique per
/// provider across all tenants, which makes redelivery idempotent. The payload is the provider-neutral event,
/// not the raw provider body.
/// </summary>
public sealed class PaymentWebhookEvent : TenantEntity
{
    private PaymentWebhookEvent() { }

    public PaymentWebhookEvent(Guid id, string provider, string providerEventId, PaymentEventType eventType, string providerEventType,
        DateTimeOffset occurredAt, DateTimeOffset receivedAt, string payloadJson, bool matched) : base(id)
    {
        if (!Enum.IsDefined(eventType)) throw new ArgumentOutOfRangeException(nameof(eventType));
        Provider = TenantAccount.Code(provider, 40);
        ProviderEventId = TenantAccount.Text(providerEventId, 200);
        EventType = eventType;
        ProviderEventType = TenantAccount.Text(providerEventType, 120);
        OccurredAt = occurredAt.ToUniversalTime();
        ReceivedAt = receivedAt.ToUniversalTime();
        PayloadJson = TenantAccount.Text(payloadJson, 20_000);
        Status = matched ? PaymentWebhookEventStatus.Received : PaymentWebhookEventStatus.Unmatched;
    }

    public string Provider { get; private set; } = "";
    public string ProviderEventId { get; private set; } = "";
    public PaymentEventType EventType { get; private set; }
    public string ProviderEventType { get; private set; } = "";
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public string PayloadJson { get; private set; } = "{}";
    public PaymentWebhookEventStatus Status { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public string? Outcome { get; private set; }

    public bool IsPending => Status == PaymentWebhookEventStatus.Received;

    public void MarkProcessed(DateTimeOffset at, string outcome) => Finish(PaymentWebhookEventStatus.Processed, at, outcome);

    public void MarkIgnored(DateTimeOffset at, string reason) => Finish(PaymentWebhookEventStatus.Ignored, at, reason);

    private void Finish(PaymentWebhookEventStatus status, DateTimeOffset at, string outcome)
    {
        if (!IsPending) throw new InvalidOperationException("Only a received payment event can be processed.");
        Status = status;
        ProcessedAt = at.ToUniversalTime();
        Outcome = TenantAccount.Text(outcome, 1_000);
    }
}
