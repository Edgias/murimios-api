using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.Shared;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.Fake;

/// <summary>Bound from <c>Payments:Fake</c>.</summary>
public sealed class FakePaymentOptions
{
    public const string SectionName = "Payments:Fake";
    public string WebhookSecret { get; set; } = "fake-webhook-secret-for-development-only";
}

/// <summary>
/// In-memory payment provider for Development and tests. It never calls a network. Webhook bodies are the
/// neutral event JSON, signed with HMAC-SHA256 of the configured secret in the <c>Fake-Signature</c> header.
/// Tests seed provider-side state with <see cref="Seed(PaymentSubscriptionSnapshot)"/> and its overloads.
/// </summary>
public sealed class FakePaymentProvider(FakePaymentOptions options, TimeProvider time) : IPaymentProvider
{
    public const string ProviderName = "fake";
    public const string SignatureHeader = "Fake-Signature";
    public static readonly Uri HostedBase = new("https://payments.fake.invalid/");

    private readonly ConcurrentDictionary<string, PaymentCustomer> customers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PaymentSubscriptionSnapshot> subscriptions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PaymentInvoiceSnapshot> invoices = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PaymentCheckoutRequest> checkouts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PaymentRefund> refunds = new(StringComparer.Ordinal);

    public string Name => ProviderName;

    public PaymentProviderCapabilities Capabilities { get; } = new([], [], [PaymentMethodKind.Card],
        AutomaticRecurring: true, HostedCheckout: true, CustomerPortal: true, Refunds: true, PaymentRequests: false, StatusPollInterval: null);

    public Task<PaymentRequestSnapshot> CreatePaymentRequestAsync(PaymentRequestCreate request, CancellationToken cancellationToken)
        => throw new PaymentProviderException("The fake card provider renews automatically and takes no payment requests.");

    public Task<PaymentRequestSnapshot?> GetPaymentRequestAsync(string reference, CancellationToken cancellationToken)
        => Task.FromResult<PaymentRequestSnapshot?>(null);

    public IReadOnlyDictionary<string, PaymentCustomer> Customers => customers;
    public IReadOnlyDictionary<string, PaymentCheckoutRequest> Checkouts => checkouts;

    public Task<string> UpsertCustomerAsync(PaymentCustomer customer, CancellationToken cancellationToken)
    {
        string reference = customer.ExistingReference ?? $"fake_cus_{customer.TenantId:N}";
        customers[reference] = customer with { ExistingReference = reference };
        return Task.FromResult(reference);
    }

    public Task<PaymentRedirect> StartCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken)
    {
        RequireCustomer(request.CustomerReference);
        string session = "fake_cs_" + Hash(request.IdempotencyKey)[..24];
        checkouts[session] = request;
        return Task.FromResult(new PaymentRedirect(session, new Uri(HostedBase, $"checkout/{session}"), time.GetUtcNow().AddHours(1)));
    }

    public Task<PaymentRedirect> StartSetupAsync(PaymentSetupRequest request, CancellationToken cancellationToken)
    {
        RequireCustomer(request.CustomerReference);
        string session = "fake_ss_" + Hash(request.IdempotencyKey)[..24];
        return Task.FromResult(new PaymentRedirect(session, new Uri(HostedBase, $"setup/{session}"), time.GetUtcNow().AddHours(1)));
    }

    public Task<PaymentRedirect> OpenCustomerPortalAsync(string customerReference, Uri returnUrl, CancellationToken cancellationToken)
    {
        RequireCustomer(customerReference);
        string session = "fake_bps_" + Guid.NewGuid().ToString("N")[..24];
        return Task.FromResult(new PaymentRedirect(session, new Uri(HostedBase, $"portal/{session}?return={Uri.EscapeDataString(returnUrl.ToString())}"), null));
    }

    public Task<PaymentSubscriptionSnapshot> ChangeSubscriptionAsync(string subscriptionReference, PaymentPlanPrice plan, CancellationToken cancellationToken)
    {
        PaymentSubscriptionSnapshot current = RequireSubscription(subscriptionReference);
        PaymentSubscriptionSnapshot changed = current with { PlanVersionId = plan.PlanVersionId, PriceReference = PriceReference(plan) };
        subscriptions[subscriptionReference] = changed;
        return Task.FromResult(changed);
    }

    public Task<PaymentSubscriptionSnapshot> CancelSubscriptionAsync(string subscriptionReference, bool atPeriodEnd, CancellationToken cancellationToken)
    {
        PaymentSubscriptionSnapshot current = RequireSubscription(subscriptionReference);
        DateTimeOffset now = time.GetUtcNow();
        PaymentSubscriptionSnapshot cancelled = atPeriodEnd
            ? current with { CancelAt = current.CurrentPeriodEndsAt }
            : current with { State = PaymentSubscriptionState.Cancelled, EndedAt = now };
        subscriptions[subscriptionReference] = cancelled;
        return Task.FromResult(cancelled);
    }

    public Task<PaymentSubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionReference, CancellationToken cancellationToken)
        => Task.FromResult(subscriptions.GetValueOrDefault(subscriptionReference));

    public Task<IReadOnlyList<PaymentSubscriptionSnapshot>> ListSubscriptionsAsync(string customerReference, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<PaymentSubscriptionSnapshot>>(subscriptions.Values.Where(x => x.CustomerReference == customerReference)
            .OrderBy(x => x.Reference, StringComparer.Ordinal).ToArray());

    public Task<PaymentInvoiceSnapshot?> GetInvoiceAsync(string invoiceReference, CancellationToken cancellationToken)
        => Task.FromResult(invoices.GetValueOrDefault(invoiceReference));

    public Task<PaymentRefund> RefundAsync(PaymentRefundRequest request, CancellationToken cancellationToken)
    {
        if (refunds.TryGetValue(request.IdempotencyKey, out PaymentRefund? earlier)) return Task.FromResult(earlier);
        PaymentInvoiceSnapshot invoice = invoices.GetValueOrDefault(request.InvoiceReference)
            ?? throw new PaymentProviderException("The fake provider has no such invoice.");
        if (invoice.State != PaymentInvoiceState.Paid) throw new PaymentProviderException("The invoice has no settled payment to refund.");
        decimal amount = request.Amount ?? invoice.Total;
        if (amount <= 0 || amount > invoice.Total) throw new PaymentProviderException("The refund amount is outside the paid total.");
        var refund = new PaymentRefund("fake_re_" + Hash(request.IdempotencyKey)[..24], amount, invoice.Currency, "succeeded");
        refunds[request.IdempotencyKey] = refund;
        return Task.FromResult(refund);
    }

    public Task<PaymentWebhookParseResult> ParseWebhookAsync(PaymentWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        if (!delivery.Headers.TryGetValue(SignatureHeader, out string? signature) || string.IsNullOrWhiteSpace(signature))
            return Task.FromResult(PaymentWebhookParseResult.Rejected($"The {SignatureHeader} header is missing."));
        byte[] expected = Encoding.ASCII.GetBytes(Sign(delivery.Body));
        if (!CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature.Trim())))
            return Task.FromResult(PaymentWebhookParseResult.Rejected("The webhook signature does not match."));
        PaymentProviderEvent paymentEvent;
        try
        {
            paymentEvent = PaymentEventJson.Deserialize(delivery.Body);
        }
        catch (System.Text.Json.JsonException)
        {
            return Task.FromResult(PaymentWebhookParseResult.Rejected("The webhook body is not a payment event."));
        }
        return Task.FromResult(paymentEvent.Provider == ProviderName
            ? PaymentWebhookParseResult.Accepted(paymentEvent)
            : PaymentWebhookParseResult.Ignored(paymentEvent.EventId, paymentEvent.ProviderEventType));
    }

    /// <summary>The <see cref="SignatureHeader"/> value for a body.</summary>
    public string Sign(string body)
        => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.WebhookSecret), Encoding.UTF8.GetBytes(body)));

    /// <summary>Serializes a neutral event as a webhook body; returns the body and its signature.</summary>
    public (string Body, string Signature) CreateWebhook(PaymentProviderEvent paymentEvent)
    {
        string body = PaymentEventJson.Serialize(paymentEvent);
        return (body, Sign(body));
    }

    public void Seed(PaymentSubscriptionSnapshot subscription) => subscriptions[subscription.Reference] = subscription;

    public void Seed(PaymentInvoiceSnapshot invoice) => invoices[invoice.Reference] = invoice;

    public static string PriceReference(PaymentPlanPrice plan) => $"fake_price_{plan.PlanCode}_v{plan.PlanVersion}_{plan.Currency}".ToLowerInvariant();

    private void RequireCustomer(string reference)
    {
        if (!customers.ContainsKey(reference)) throw new PaymentProviderException("The fake provider has no such customer.");
    }

    private PaymentSubscriptionSnapshot RequireSubscription(string reference)
        => subscriptions.GetValueOrDefault(reference) ?? throw new PaymentProviderException("The fake provider has no such subscription.");

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
