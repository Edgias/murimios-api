using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EdgIQ.MurimiOS.Application.Common.Payments;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.FakeMobileMoney;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;

/// <summary>Bound from <c>Payments:FakeMobileMoney</c>.</summary>
public sealed class FakeMobileMoneyOptions
{
    public const string SectionName = "Payments:FakeMobileMoney";
    public string WebhookSecret { get; set; } = "fake-mobile-money-secret-for-development-only";
    /// <summary>How long the payer has to approve a request.</summary>
    public int RequestLifetimeMinutes { get; set; } = 15;
    public int PollSeconds { get; set; } = 120;
    /// <summary>Fee the fake provider keeps from each settlement, in percent, so charged and settled differ.</summary>
    public decimal SettlementFeePercent { get; set; } = 1.5m;
    /// <summary>When false the fake behaves like a provider whose callbacks never arrive: only polling learns outcomes.</summary>
    public bool SendCallbacks { get; set; } = true;
}

/// <summary>A callback the fake provider "sends": the body and its signature, for a test or a developer to post.</summary>
public sealed record FakeMobileMoneyCallback(string Body, string Signature);

/// <summary>
/// An in-memory pay-by-approval provider in the style of mobile money (task 28), for Development and tests only.
/// It is the template for a real per-country adapter: no hosted checkout and no automatic renewal; each payment is
/// a request the payer approves on their phone; outcomes arrive asynchronously by a signed callback in the
/// provider's own JSON (mapped to the neutral event here) or by status query; requests expire. It never calls a
/// network. Tests drive the payer with <see cref="Approve"/>, <see cref="Decline"/> and the clock.
/// </summary>
public sealed class FakeMobileMoneyProvider(FakeMobileMoneyOptions options, TimeProvider time) : IPaymentProvider
{
    public const string ProviderName = "fake-mobile-money";
    public const string SignatureHeader = "FakeMobileMoney-Signature";
    public static readonly Uri HostedBase = new("https://mobile-money.fake.invalid/");

    /// <summary>The seven first African launch markets and their currencies (ADR 0016, task 27).</summary>
    public static readonly string[] Countries = ["BW", "KE", "TZ", "UG", "ZA", "ZM", "ZW"];
    public static readonly string[] Currencies = ["BWP", "KES", "TZS", "UGX", "USD", "ZAR", "ZMW", "ZWG"];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private readonly ConcurrentDictionary<string, PaymentRequestSnapshot> requests = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> byIdempotencyKey = new(StringComparer.Ordinal);
    private int eventSequence;

    public string Name => ProviderName;

    public PaymentProviderCapabilities Capabilities { get; } = new(Countries, Currencies, [PaymentMethodKind.MobileMoney],
        AutomaticRecurring: false, HostedCheckout: false, CustomerPortal: false, Refunds: false, PaymentRequests: true,
        StatusPollInterval: TimeSpan.FromSeconds(Math.Clamp(options.PollSeconds, 30, 86_400)));

    public IReadOnlyDictionary<string, PaymentRequestSnapshot> Requests => requests;

    public Task<string> UpsertCustomerAsync(PaymentCustomer customer, CancellationToken cancellationToken)
        => Task.FromResult(customer.ExistingReference ?? $"fmm_cus_{customer.TenantId:N}");

    public Task<PaymentRequestSnapshot> CreatePaymentRequestAsync(PaymentRequestCreate request, CancellationToken cancellationToken)
    {
        if (request.Amount <= 0) throw new PaymentProviderException("The amount must be positive.");
        if (!Capabilities.CoversCurrency(request.Currency)) throw new PaymentProviderException($"The fake mobile money provider does not take {request.Currency}.");
        string reference = byIdempotencyKey.GetOrAdd(request.IdempotencyKey, key => "fmm_req_" + Hash(key)[..24]);
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset latest = now.AddMinutes(options.RequestLifetimeMinutes);
        PaymentRequestSnapshot created = requests.GetOrAdd(reference, _ => new PaymentRequestSnapshot(reference, request.CustomerReference,
            PaymentRequestState.Pending, request.Amount, request.Currency.ToUpperInvariant(),
            request.ExpiresAt is { } asked && asked < latest ? asked : latest,
            new Uri(HostedBase, $"approve/{reference}"), null, null, null, null));
        return Task.FromResult(created);
    }

    public Task<PaymentRequestSnapshot?> GetPaymentRequestAsync(string reference, CancellationToken cancellationToken)
        => Task.FromResult(requests.TryGetValue(reference, out PaymentRequestSnapshot? request) ? Current(request) : null);

    /// <summary>The payer approves. Returns the callback, or null when callbacks are switched off (a missing callback).</summary>
    public FakeMobileMoneyCallback? Approve(string reference, decimal? chargedAmount = null)
    {
        PaymentRequestSnapshot request = Pending(reference);
        DateTimeOffset now = time.GetUtcNow();
        decimal charged = chargedAmount ?? request.Amount;
        decimal settled = decimal.Round(charged * (1 - options.SettlementFeePercent / 100m), 2, MidpointRounding.AwayFromZero);
        PaymentRequestSnapshot done = request with
        {
            State = PaymentRequestState.Succeeded, CompletedAt = now,
            Charged = new PaymentMoney(charged, request.Currency), Settled = new PaymentMoney(settled, request.Currency)
        };
        requests[reference] = done;
        return options.SendCallbacks ? Callback(reference) : null;
    }

    /// <summary>The payer declines (or has insufficient funds).</summary>
    public FakeMobileMoneyCallback? Decline(string reference, string reason = "Payer declined the request.")
    {
        PaymentRequestSnapshot request = Pending(reference);
        requests[reference] = request with { State = PaymentRequestState.Failed, CompletedAt = time.GetUtcNow(), FailureReason = reason };
        return options.SendCallbacks ? Callback(reference) : null;
    }

    /// <summary>A signed callback for the request's current state, as the provider would send it (again).</summary>
    public FakeMobileMoneyCallback Callback(string reference)
    {
        PaymentRequestSnapshot request = Current(requests[reference]);
        int sequence = Interlocked.Increment(ref eventSequence);
        var body = new FakeMobileMoneyCallbackBody(
            $"fmm_evt_{Hash(reference)[..12]}_{sequence.ToString(CultureInfo.InvariantCulture)}",
            "request." + request.State.ToString().ToLowerInvariant(),
            time.GetUtcNow(),
            new FakeMobileMoneyRequestBody(request.Reference, request.CustomerReference, request.State.ToString().ToLowerInvariant(), request.Amount,
                request.Currency, request.ExpiresAt, request.CompletedAt, request.Charged?.Amount, request.Settled?.Amount, request.FailureReason));
        string json = JsonSerializer.Serialize(body, Json);
        return new FakeMobileMoneyCallback(json, Sign(json));
    }

    public Task<PaymentWebhookParseResult> ParseWebhookAsync(PaymentWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        if (!delivery.Headers.TryGetValue(SignatureHeader, out string? signature) || string.IsNullOrWhiteSpace(signature))
            return Task.FromResult(PaymentWebhookParseResult.Rejected($"The {SignatureHeader} header is missing."));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sign(delivery.Body)), Encoding.ASCII.GetBytes(signature.Trim())))
            return Task.FromResult(PaymentWebhookParseResult.Rejected("The webhook signature does not match."));
        FakeMobileMoneyCallbackBody? body;
        try
        {
            body = JsonSerializer.Deserialize<FakeMobileMoneyCallbackBody>(delivery.Body, Json);
        }
        catch (JsonException)
        {
            body = null;
        }
        if (body?.Request is not { } request || string.IsNullOrWhiteSpace(body.Id))
            return Task.FromResult(PaymentWebhookParseResult.Rejected("The webhook body is not a payment request callback."));
        PaymentRequestState? state = request.Status switch
        {
            "pending" => PaymentRequestState.Pending,
            "succeeded" => PaymentRequestState.Succeeded,
            "failed" => PaymentRequestState.Failed,
            "expired" => PaymentRequestState.Expired,
            _ => null
        };
        if (state is null) return Task.FromResult(PaymentWebhookParseResult.Ignored(body.Id, body.Type));
        var snapshot = new PaymentRequestSnapshot(request.Reference, request.Customer, state.Value, request.Amount, request.Currency, request.ExpiresAt,
            null, request.CompletedAt,
            request.Charged is { } charged ? new PaymentMoney(charged, request.Currency) : null,
            request.Settled is { } settled ? new PaymentMoney(settled, request.Currency) : null,
            request.FailureReason);
        return Task.FromResult(PaymentWebhookParseResult.Accepted(new PaymentProviderEvent(ProviderName, body.Id, PaymentEventType.PaymentRequestUpdated,
            body.Type, body.OccurredAt, request.Customer, PaymentRequest: snapshot)));
    }

    // Card and subscription operations do not exist at a pay-by-approval provider.
    public Task<PaymentRedirect> StartCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken) => throw NotSupported("hosted checkout");
    public Task<PaymentRedirect> StartSetupAsync(PaymentSetupRequest request, CancellationToken cancellationToken) => throw NotSupported("saved payment methods");
    public Task<PaymentRedirect> OpenCustomerPortalAsync(string customerReference, Uri returnUrl, CancellationToken cancellationToken) => throw NotSupported("a customer portal");
    public Task<PaymentSubscriptionSnapshot> ChangeSubscriptionAsync(string subscriptionReference, PaymentPlanPrice plan, CancellationToken cancellationToken) => throw NotSupported("subscriptions");
    public Task<PaymentSubscriptionSnapshot> CancelSubscriptionAsync(string subscriptionReference, bool atPeriodEnd, CancellationToken cancellationToken) => throw NotSupported("subscriptions");
    public Task<PaymentSubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionReference, CancellationToken cancellationToken) => Task.FromResult<PaymentSubscriptionSnapshot?>(null);
    public Task<IReadOnlyList<PaymentSubscriptionSnapshot>> ListSubscriptionsAsync(string customerReference, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<PaymentSubscriptionSnapshot>>([]);
    public Task<PaymentInvoiceSnapshot?> GetInvoiceAsync(string invoiceReference, CancellationToken cancellationToken) => Task.FromResult<PaymentInvoiceSnapshot?>(null);
    public Task<PaymentRefund> RefundAsync(PaymentRefundRequest request, CancellationToken cancellationToken) => throw NotSupported("refunds");

    public string Sign(string body)
        => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.WebhookSecret), Encoding.UTF8.GetBytes(body)));

    /// <summary>A pending request past its expiry reads as expired, as a real provider would report it.</summary>
    private PaymentRequestSnapshot Current(PaymentRequestSnapshot request)
    {
        if (request.State != PaymentRequestState.Pending || time.GetUtcNow() < request.ExpiresAt) return request;
        PaymentRequestSnapshot expired = request with { State = PaymentRequestState.Expired, CompletedAt = request.ExpiresAt };
        requests[request.Reference] = expired;
        return expired;
    }

    private PaymentRequestSnapshot Pending(string reference)
    {
        PaymentRequestSnapshot request = requests.TryGetValue(reference, out PaymentRequestSnapshot? found) ? Current(found)
            : throw new PaymentProviderException("The fake mobile money provider has no such request.");
        return request.State == PaymentRequestState.Pending ? request : throw new PaymentProviderException($"The request is already {request.State}.");
    }

    private static PaymentProviderException NotSupported(string feature) => new($"The fake mobile money provider has no {feature}.");

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>The fake provider's own callback format, deliberately not the neutral event, so the adapter shows the mapping a real one needs.</summary>
internal sealed record FakeMobileMoneyCallbackBody(string Id, string Type, DateTimeOffset OccurredAt, FakeMobileMoneyRequestBody? Request);

internal sealed record FakeMobileMoneyRequestBody(string Reference, string? Customer, string Status, decimal Amount, string Currency,
    DateTimeOffset ExpiresAt, DateTimeOffset? CompletedAt, decimal? Charged, decimal? Settled, string? FailureReason);
