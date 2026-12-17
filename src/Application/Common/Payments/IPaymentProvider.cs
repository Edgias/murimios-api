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
    /// <summary>Lower-case provider key stored on billing accounts, routing rows and payment requests, and used in the webhook route.</summary>
    string Name { get; }

    /// <summary>
    /// What the adapter can do. Billing asks this instead of assuming card behaviour: for example a provider
    /// without <see cref="PaymentProviderCapabilities.AutomaticRecurring"/> is renewed by MurimiOS issuing an
    /// invoice and a payment request at each period end.
    /// </summary>
    PaymentProviderCapabilities Capabilities { get; }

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
    /// Asks the payer to approve one payment out of band (for example a mobile money prompt on their phone).
    /// The result is <see cref="PaymentRequestState.Pending"/> until the payer approves or declines it or it
    /// expires; the outcome arrives by webhook or by <see cref="GetPaymentRequestAsync"/>. Only for providers
    /// with <see cref="PaymentProviderCapabilities.PaymentRequests"/>; others throw <see cref="PaymentProviderException"/>.
    /// The idempotency key makes a retried call return the same request.
    /// </summary>
    Task<PaymentRequestSnapshot> CreatePaymentRequestAsync(PaymentRequestCreate request, CancellationToken cancellationToken);

    /// <summary>
    /// Current state of a payment request, for providers whose callbacks cannot be relied on. Null when the
    /// provider has no such request or does not support payment requests.
    /// </summary>
    Task<PaymentRequestSnapshot?> GetPaymentRequestAsync(string reference, CancellationToken cancellationToken);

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
/// <param name="Charged">What the provider reports it charged the payer, when it reports it.</param>
/// <param name="Settled">What the provider reports it settled to the merchant, when it reports it.</param>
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
    DateTimeOffset? PaidAt,
    PaymentMoney? Charged = null,
    PaymentMoney? Settled = null);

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
    PaymentDisputeSnapshot? Dispute = null,
    PaymentRequestSnapshot? PaymentRequest = null)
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

/// <summary>How the payer pays. Only the kinds the registered adapters need are listed.</summary>
public enum PaymentMethodKind { Card = 1, MobileMoney = 2 }

/// <summary>
/// What a provider adapter declares about itself. Empty <see cref="Countries"/> or <see cref="Currencies"/>
/// mean "not restricted". Routing refuses a route the provider does not cover.
/// </summary>
/// <param name="AutomaticRecurring">The provider charges a saved payment method at each renewal and reports the result.</param>
/// <param name="HostedCheckout">The provider hosts a subscription checkout page (<see cref="IPaymentProvider.StartCheckoutAsync"/>).</param>
/// <param name="CustomerPortal">The provider hosts a self-service portal (<see cref="IPaymentProvider.OpenCustomerPortalAsync"/>).</param>
/// <param name="Refunds">The provider refunds through <see cref="IPaymentProvider.RefundAsync"/>.</param>
/// <param name="PaymentRequests">The provider takes one-off pay-by-approval requests (<see cref="IPaymentProvider.CreatePaymentRequestAsync"/>).</param>
/// <param name="StatusPollInterval">How often the Worker may ask for the state of a pending request; null when the provider cannot be polled.</param>
public sealed record PaymentProviderCapabilities(
    IReadOnlyCollection<string> Countries,
    IReadOnlyCollection<string> Currencies,
    IReadOnlyCollection<PaymentMethodKind> MethodKinds,
    bool AutomaticRecurring,
    bool HostedCheckout,
    bool CustomerPortal,
    bool Refunds,
    bool PaymentRequests,
    TimeSpan? StatusPollInterval)
{
    public bool StatusPolling => StatusPollInterval is not null;

    public bool CoversCountry(string? countryCode) => Countries.Count == 0
        || (countryCode is not null && Countries.Contains(countryCode.Trim().ToUpperInvariant(), StringComparer.Ordinal));

    public bool CoversCurrency(string? currency) => Currencies.Count == 0
        || (currency is not null && Currencies.Contains(currency.Trim().ToUpperInvariant(), StringComparer.Ordinal));

    /// <summary>Rejects declarations billing could not work with. Called for every registered adapter at startup.</summary>
    public void Validate(string provider)
    {
        string? problem = MethodKinds.Count == 0 ? "declares no payment method kind"
            : !AutomaticRecurring && !PaymentRequests ? "can neither charge automatically nor take payment requests"
            : AutomaticRecurring && !HostedCheckout ? "charges automatically but has no hosted checkout to save a payment method"
            : StatusPollInterval is { } interval && (interval < TimeSpan.FromSeconds(30) || interval > TimeSpan.FromDays(1)) ? "declares a poll interval outside 30 seconds to 1 day"
            : Countries.Any(x => x.Length != 2 || x != x.ToUpperInvariant()) ? "declares a country that is not an upper-case ISO alpha-2 code"
            : Currencies.Any(x => x.Length != 3 || x != x.ToUpperInvariant()) ? "declares a currency that is not an upper-case ISO alpha-3 code"
            : null;
        if (problem is not null) throw new InvalidOperationException($"Payment provider '{provider}' {problem}.");
    }
}

public enum PaymentRequestState { Pending = 1, Succeeded = 2, Failed = 3, Expired = 4 }

/// <summary>An amount in major units with its ISO 4217 code.</summary>
public sealed record PaymentMoney(decimal Amount, string Currency);

/// <param name="InvoiceReference">The MurimiOS invoice number the payer sees.</param>
/// <param name="ExpiresAt">Requested expiry; the provider may shorten it and reports the real one.</param>
public sealed record PaymentRequestCreate(
    Guid TenantId,
    string CustomerReference,
    string InvoiceReference,
    decimal Amount,
    string Currency,
    string Description,
    DateTimeOffset? ExpiresAt,
    string IdempotencyKey);

/// <param name="ApprovalUrl">A page the payer can open to approve, when the provider has one (a USSD push has none).</param>
/// <param name="Charged">What the provider charged the payer, once it succeeded.</param>
/// <param name="Settled">What the provider settles to the merchant, when it reports it (after its fees, possibly in another currency).</param>
public sealed record PaymentRequestSnapshot(
    string Reference,
    string? CustomerReference,
    PaymentRequestState State,
    decimal Amount,
    string Currency,
    DateTimeOffset ExpiresAt,
    Uri? ApprovalUrl,
    DateTimeOffset? CompletedAt,
    PaymentMoney? Charged,
    PaymentMoney? Settled,
    string? FailureReason);

/// <summary>A provider call failed. The message must not contain keys or card data.</summary>
public sealed class PaymentProviderException(string message, Exception? innerException = null) : Exception(message, innerException);
