using EdgIQ.MurimiOS.Domain.PaymentWebhookEvent;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;

namespace EdgIQ.MurimiOS.Application.Common.Payments;

/// <summary>
/// A payment processor, in MurimiOS terms only. Provider references are opaque strings that are stored
/// together with <see cref="Name"/>; nothing provider-specific crosses this port. Card details never reach
/// MurimiOS: checkout, payment-method setup and self-service all happen on provider-hosted pages.
/// See docs/payments.md for how to add a provider.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Lower-case provider code stored on billing accounts and used in the webhook route.</summary>
    string Name { get; }

    /// <summary>Creates the provider customer, or updates it when <see cref="PaymentCustomer.ExistingReference"/> is set.</summary>
    Task<string> UpsertCustomerAsync(PaymentCustomer customer, CancellationToken cancellationToken);

    /// <summary>Starts a hosted checkout that subscribes the customer to the plan price.</summary>
    Task<PaymentRedirect> StartCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken);

    /// <summary>Starts a hosted session that only saves a payment method for later charges.</summary>
    Task<PaymentRedirect> StartSetupAsync(PaymentSetupRequest request, CancellationToken cancellationToken);

    /// <summary>Opens the provider's customer portal (payment methods, invoices, cancellation).</summary>
    Task<PaymentRedirect> OpenCustomerPortalAsync(string customerReference, Uri returnUrl, CancellationToken cancellationToken);

    Task<PaymentSubscriptionSnapshot> ChangeSubscriptionAsync(string subscriptionReference, PaymentPlanPrice plan, CancellationToken cancellationToken);

    Task<PaymentSubscriptionSnapshot> CancelSubscriptionAsync(string subscriptionReference, bool atPeriodEnd, CancellationToken cancellationToken);

    /// <summary>Null when the provider has no such subscription.</summary>
    Task<PaymentSubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionReference, CancellationToken cancellationToken);

    Task<IReadOnlyList<PaymentSubscriptionSnapshot>> ListSubscriptionsAsync(string customerReference, CancellationToken cancellationToken);

    /// <summary>Null when the provider has no such invoice.</summary>
    Task<PaymentInvoiceSnapshot?> GetInvoiceAsync(string invoiceReference, CancellationToken cancellationToken);

    Task<PaymentRefund> RefundAsync(PaymentRefundRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies the signature of a webhook delivery and translates it into a neutral event. An unverified
    /// delivery is <see cref="PaymentWebhookParseResult.Rejected"/>; a verified one that MurimiOS does not act
    /// on is <see cref="PaymentWebhookParseResult.Ignored"/>.
    /// </summary>
    Task<PaymentWebhookParseResult> ParseWebhookAsync(PaymentWebhookDelivery delivery, CancellationToken cancellationToken);
}

public sealed record PaymentCustomer(Guid TenantId, string Email, string Name, string CountryCode, string? ExistingReference = null);

/// <summary>A plan version to charge; the adapter maps it to its own price by configuration.</summary>
public sealed record PaymentPlanPrice(Guid PlanVersionId, string PlanCode, int PlanVersion, BillingInterval Interval, decimal Amount, string Currency);

public sealed record PaymentCheckoutRequest(Guid TenantId, string CustomerReference, PaymentPlanPrice Plan, Uri SuccessUrl, Uri CancelUrl, string IdempotencyKey);

public sealed record PaymentSetupRequest(Guid TenantId, string CustomerReference, string Currency, Uri SuccessUrl, Uri CancelUrl, string IdempotencyKey);

public sealed record PaymentRedirect(string SessionReference, Uri Url, DateTimeOffset? ExpiresAt);

public sealed record PaymentRefundRequest(string InvoiceReference, decimal? Amount, string Currency, string Reason, string IdempotencyKey);

public sealed record PaymentRefund(string Reference, decimal Amount, string Currency, string Status);

public enum PaymentSubscriptionState { Incomplete = 1, Trialing = 2, Active = 3, PastDue = 4, Unpaid = 5, Paused = 6, Cancelled = 7 }

public enum PaymentInvoiceState { Draft = 1, Open = 2, Paid = 3, Void = 4, Uncollectible = 5 }

/// <param name="PlanVersionId">The MurimiOS plan version the subscription was started for, when the provider carries it back.</param>
public sealed record PaymentSubscriptionSnapshot(
    string Reference,
    string? CustomerReference,
    PaymentSubscriptionState State,
    DateTimeOffset CurrentPeriodStartsAt,
    DateTimeOffset CurrentPeriodEndsAt,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset? CancelAt,
    DateTimeOffset? EndedAt,
    string? PriceReference,
    Guid? PlanVersionId);

/// <param name="Tax">Tax calculated by the provider; MurimiOS only records it.</param>
public sealed record PaymentInvoiceSnapshot(
    string Reference,
    string? CustomerReference,
    string? SubscriptionReference,
    string? Number,
    PaymentInvoiceState State,
    decimal Total,
    decimal Tax,
    decimal AmountDue,
    string Currency,
    DateTimeOffset IssuedAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? PaidAt);

public sealed record PaymentDisputeSnapshot(string Reference, string? CustomerReference, decimal Amount, string Currency, string Reason);

/// <summary>A neutral payment event, as stored on <c>saas.payment_webhook_events</c>.</summary>
public sealed record PaymentProviderEvent(
    string Provider,
    string EventId,
    PaymentEventType Type,
    string ProviderEventType,
    DateTimeOffset OccurredAt,
    string? CustomerReference,
    PaymentInvoiceSnapshot? Invoice = null,
    PaymentSubscriptionSnapshot? Subscription = null,
    PaymentDisputeSnapshot? Dispute = null)
{
    public string? SubscriptionReference => Subscription?.Reference ?? Invoice?.SubscriptionReference;
}

/// <summary>The raw delivery as received. Header names are case-insensitive.</summary>
public sealed record PaymentWebhookDelivery(string Body, IReadOnlyDictionary<string, string> Headers, DateTimeOffset ReceivedAt);

public sealed record PaymentWebhookParseResult
{
    private PaymentWebhookParseResult() { }

    public PaymentProviderEvent? Event { get; private init; }
    public string? EventId { get; private init; }
    public string? ProviderEventType { get; private init; }
    public string? RejectionReason { get; private init; }

    public bool IsRejected => RejectionReason is not null;
    public bool IsAccepted => Event is not null;

    public static PaymentWebhookParseResult Accepted(PaymentProviderEvent paymentEvent) => new() { Event = paymentEvent, EventId = paymentEvent.EventId, ProviderEventType = paymentEvent.ProviderEventType };
    public static PaymentWebhookParseResult Ignored(string eventId, string providerEventType) => new() { EventId = eventId, ProviderEventType = providerEventType };
    public static PaymentWebhookParseResult Rejected(string reason) => new() { RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Signature verification failed." : reason };
}

/// <summary>A provider call failed. The message must not contain keys or card data.</summary>
public sealed class PaymentProviderException(string message, Exception? innerException = null) : Exception(message, innerException);
