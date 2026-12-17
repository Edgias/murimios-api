using System.Net;
using System.Text;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Infrastructure.DependencyInjection;
using EdgIQ.MurimiOS.Infrastructure.Payments;
using EdgIQ.MurimiOS.Infrastructure.Payments.Fake;
using EdgIQ.MurimiOS.Infrastructure.Payments.FakeMobileMoney;
using EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;
using Microsoft.Extensions.Logging.Abstractions;
using Stripe;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;

/// <summary>
/// Behaviour every <see cref="IPaymentProvider"/> must have, card or not (tasks 18 and 28). A new provider adds
/// a subclass (see docs/payments.md): it supplies a signed delivery in its own format and a way to move its
/// clock. Card providers also derive from <see cref="CardPaymentProviderContractTests"/>.
/// </summary>
public abstract class PaymentProviderContractTests
{
    protected static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-03T16:00:00Z");
    protected static readonly Guid TenantId = Guid.Parse("6f4ddc7c-4b8f-4c06-9a52-111111111111");
    protected static readonly PaymentPlanPrice Plan = new(Guid.Parse("0d3b2c1a-9f8e-4d7c-8b6a-222222222222"), "producer", 1, BillingInterval.Monthly, 25m, "USD");

    protected abstract IPaymentProvider Provider { get; }

    /// <summary>A delivery the provider must accept, with the event id and neutral type it must map to.</summary>
    protected abstract (PaymentWebhookDelivery Delivery, string EventId, PaymentEventType Type) SignedDelivery();

    /// <summary>Moves the provider's clock; providers without time-dependent state may ignore it.</summary>
    protected abstract void AdvanceClock(TimeSpan by);

    [Fact]
    public void Provider_name_is_a_lower_case_key_and_capabilities_are_valid()
    {
        Assert.Matches("^[a-z0-9-]+$", Provider.Name);
        Provider.Capabilities.Validate(Provider.Name);
    }

    [Fact]
    public async Task Operations_outside_the_declared_capabilities_fail_as_provider_errors()
    {
        PaymentProviderCapabilities capabilities = Provider.Capabilities;
        string customer = await Provider.UpsertCustomerAsync(new PaymentCustomer(TenantId, "billing@example.test", "Murimi Farms", "ZW"), CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(customer));
        if (!capabilities.HostedCheckout)
            await Assert.ThrowsAsync<PaymentProviderException>(() => Provider.StartCheckoutAsync(new PaymentCheckoutRequest(TenantId, customer, Plan,
                new Uri("https://app.murimios.test/done"), new Uri("https://app.murimios.test/"), "checkout-x"), CancellationToken.None));
        if (!capabilities.CustomerPortal)
            await Assert.ThrowsAsync<PaymentProviderException>(() => Provider.OpenCustomerPortalAsync(customer, new Uri("https://app.murimios.test/"), CancellationToken.None));
        if (!capabilities.Refunds)
            await Assert.ThrowsAsync<PaymentProviderException>(() => Provider.RefundAsync(new PaymentRefundRequest("inv-x", null, "USD", "x", "refund-x"), CancellationToken.None));
        if (!capabilities.PaymentRequests)
        {
            await Assert.ThrowsAsync<PaymentProviderException>(() => Provider.CreatePaymentRequestAsync(Request(customer, "request-x"), CancellationToken.None));
            Assert.Null(await Provider.GetPaymentRequestAsync("missing-request", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Unknown_provider_objects_read_as_null()
    {
        Assert.Null(await Provider.GetSubscriptionAsync("missing-subscription", CancellationToken.None));
        Assert.Null(await Provider.GetInvoiceAsync("missing-invoice", CancellationToken.None));
        Assert.Null(await Provider.GetPaymentRequestAsync("missing-request", CancellationToken.None));
        Assert.Empty(await Provider.ListSubscriptionsAsync("missing-customer", CancellationToken.None));
    }

    [Fact]
    public async Task Payment_requests_are_idempotent_pending_until_settled_and_expire()
    {
        if (!Provider.Capabilities.PaymentRequests) return;
        string customer = await Provider.UpsertCustomerAsync(new PaymentCustomer(TenantId, "billing@example.test", "Murimi Farms", "ZW"), CancellationToken.None);
        string currency = Provider.Capabilities.Currencies.FirstOrDefault() ?? "USD";
        PaymentRequestSnapshot created = await Provider.CreatePaymentRequestAsync(Request(customer, "request-1", currency), CancellationToken.None);
        Assert.Equal(PaymentRequestState.Pending, created.State);
        Assert.Equal((12.5m, currency), (created.Amount, created.Currency));
        Assert.True(created.ExpiresAt > Now);
        Assert.Equal(created.Reference, (await Provider.CreatePaymentRequestAsync(Request(customer, "request-1", currency), CancellationToken.None)).Reference);
        Assert.NotEqual(created.Reference, (await Provider.CreatePaymentRequestAsync(Request(customer, "request-2", currency), CancellationToken.None)).Reference);

        PaymentRequestSnapshot? read = await Provider.GetPaymentRequestAsync(created.Reference, CancellationToken.None);
        Assert.Equal(PaymentRequestState.Pending, read?.State);
        AdvanceClock(created.ExpiresAt - Now + TimeSpan.FromSeconds(1));
        Assert.Equal(PaymentRequestState.Expired, (await Provider.GetPaymentRequestAsync(created.Reference, CancellationToken.None))?.State);
    }

    [Fact]
    public async Task Webhooks_are_accepted_only_with_a_valid_signature()
    {
        (PaymentWebhookDelivery delivery, string eventId, PaymentEventType type) = SignedDelivery();
        PaymentWebhookParseResult accepted = await Provider.ParseWebhookAsync(delivery, CancellationToken.None);
        Assert.True(accepted.IsAccepted, accepted.RejectionReason);
        Assert.Equal((Provider.Name, eventId, type), (accepted.Event!.Provider, accepted.Event.EventId, accepted.Event.Type));

        Assert.True((await Provider.ParseWebhookAsync(delivery with { Body = delivery.Body.Replace("2", "3") }, CancellationToken.None)).IsRejected);
        Assert.True((await Provider.ParseWebhookAsync(delivery with { Headers = new Dictionary<string, string>() }, CancellationToken.None)).IsRejected);
    }

    private static PaymentRequestCreate Request(string customer, string key, string currency = "USD")
        => new(TenantId, customer, "MOS-20261203-0001", 12.5m, currency, "MurimiOS invoice MOS-20261203-0001", null, key);
}

/// <summary>Card providers: hosted checkout and portal, provider-side subscriptions and refunds.</summary>
public abstract class CardPaymentProviderContractTests : PaymentProviderContractTests
{
    protected abstract void SeedSubscription(PaymentSubscriptionSnapshot subscription);
    protected abstract void SeedInvoice(PaymentInvoiceSnapshot invoice);

    [Fact]
    public async Task Customer_upsert_is_stable_and_checkout_and_portal_are_hosted_https_pages()
    {
        string customer = await Provider.UpsertCustomerAsync(new PaymentCustomer(TenantId, "billing@example.test", "Murimi Farms", "ZW"), CancellationToken.None);
        Assert.False(string.IsNullOrWhiteSpace(customer));
        Assert.Equal(customer, await Provider.UpsertCustomerAsync(new PaymentCustomer(TenantId, "new@example.test", "Murimi Farms", "ZW", customer), CancellationToken.None));

        PaymentRedirect checkout = await Provider.StartCheckoutAsync(new PaymentCheckoutRequest(TenantId, customer, Plan,
            new Uri("https://app.murimios.test/billing/done"), new Uri("https://app.murimios.test/billing"), "checkout-1"), CancellationToken.None);
        Assert.Equal(Uri.UriSchemeHttps, checkout.Url.Scheme);
        Assert.False(string.IsNullOrWhiteSpace(checkout.SessionReference));

        PaymentRedirect setup = await Provider.StartSetupAsync(new PaymentSetupRequest(TenantId, customer, "USD",
            new Uri("https://app.murimios.test/billing/done"), new Uri("https://app.murimios.test/billing"), "setup-1"), CancellationToken.None);
        Assert.Equal(Uri.UriSchemeHttps, setup.Url.Scheme);

        PaymentRedirect portal = await Provider.OpenCustomerPortalAsync(customer, new Uri("https://app.murimios.test/billing"), CancellationToken.None);
        Assert.Equal(Uri.UriSchemeHttps, portal.Url.Scheme);
    }
    [Fact]
    public async Task Subscriptions_can_be_listed_changed_and_cancelled()
    {
        string customer = await Provider.UpsertCustomerAsync(new PaymentCustomer(TenantId, "billing@example.test", "Murimi Farms", "ZW"), CancellationToken.None);
        SeedSubscription(new PaymentSubscriptionSnapshot("sub-contract", customer, PaymentSubscriptionState.Active, Now, Now.AddMonths(1), null, null, null, null, Plan.PlanVersionId));
        Assert.Single(await Provider.ListSubscriptionsAsync(customer, CancellationToken.None));

        PaymentPlanPrice annual = Plan with { PlanVersionId = Guid.NewGuid(), PlanVersion = 2, Interval = BillingInterval.Annual, Amount = 250m };
        PaymentSubscriptionSnapshot changed = await Provider.ChangeSubscriptionAsync("sub-contract", annual, CancellationToken.None);
        Assert.Equal(annual.PlanVersionId, changed.PlanVersionId);

        PaymentSubscriptionSnapshot scheduled = await Provider.CancelSubscriptionAsync("sub-contract", atPeriodEnd: true, CancellationToken.None);
        Assert.Equal(PaymentSubscriptionState.Active, scheduled.State);
        Assert.NotNull(scheduled.CancelAt);
        PaymentSubscriptionSnapshot cancelled = await Provider.CancelSubscriptionAsync("sub-contract", atPeriodEnd: false, CancellationToken.None);
        Assert.Equal(PaymentSubscriptionState.Cancelled, cancelled.State);
    }
    [Fact]
    public async Task Refund_is_idempotent_and_limited_to_the_paid_total()
    {
        SeedInvoice(new PaymentInvoiceSnapshot("inv-contract", "cus", null, "INV-1", PaymentInvoiceState.Paid, 28.75m, 3.75m, 0m, "USD", Now, null, Now));
        PaymentRefund first = await Provider.RefundAsync(new PaymentRefundRequest("inv-contract", 10m, "USD", "goodwill", "refund-1"), CancellationToken.None);
        PaymentRefund again = await Provider.RefundAsync(new PaymentRefundRequest("inv-contract", 10m, "USD", "goodwill", "refund-1"), CancellationToken.None);
        Assert.Equal(first.Reference, again.Reference);
        Assert.Equal(10m, first.Amount);
        await Assert.ThrowsAsync<PaymentProviderException>(() => Provider.RefundAsync(
            new PaymentRefundRequest("inv-contract", 100m, "USD", "too much", "refund-2"), CancellationToken.None));
    }
}

public sealed class FakePaymentProviderContractTests : CardPaymentProviderContractTests
{
    private readonly FakePaymentProvider fake = new(new FakePaymentOptions(), new FixedClock(Now));

    protected override IPaymentProvider Provider => fake;
    protected override void SeedSubscription(PaymentSubscriptionSnapshot subscription) => fake.Seed(subscription);
    protected override void SeedInvoice(PaymentInvoiceSnapshot invoice) => fake.Seed(invoice);
    protected override void AdvanceClock(TimeSpan by) { }

    protected override (PaymentWebhookDelivery, string, PaymentEventType) SignedDelivery()
    {
        var paymentEvent = new PaymentProviderEvent(Provider.Name, "evt-contract-1", PaymentEventType.PaymentFailed, "invoice.payment_failed", Now, "cus",
            new PaymentInvoiceSnapshot("inv-1", "cus", "sub-1", "INV-1", PaymentInvoiceState.Open, 28.75m, 3.75m, 28.75m, "USD", Now, null, null));
        (string body, string signature) = fake.CreateWebhook(paymentEvent);
        return (new PaymentWebhookDelivery(body, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [FakePaymentProvider.SignatureHeader] = signature }, Now),
            "evt-contract-1", PaymentEventType.PaymentFailed);
    }

    [Fact]
    public async Task Fake_provider_ignores_events_from_another_provider()
    {
        (string body, string signature) = fake.CreateWebhook(new PaymentProviderEvent("other", "evt-x", PaymentEventType.DisputeOpened, "x", Now, null));
        PaymentWebhookParseResult result = await fake.ParseWebhookAsync(new PaymentWebhookDelivery(body,
            new Dictionary<string, string> { [FakePaymentProvider.SignatureHeader] = signature }, Now), CancellationToken.None);
        Assert.False(result.IsAccepted);
        Assert.False(result.IsRejected);
    }
}

/// <summary>The Stripe adapter against the shared contract, with recorded payloads and a stub HTTP client.</summary>
public sealed class StripePaymentProviderContractTests : PaymentProviderContractTests
{
    private const string Secret = "whsec_test_murimios_recorded_payloads";
    private static readonly DateTimeOffset ReceivedAt = DateTimeOffset.FromUnixTimeSeconds(1796313600 + 30);
    private readonly StripePaymentProvider stripe;

    public StripePaymentProviderContractTests()
    {
        var options = new StripePaymentOptions { SecretKey = "sk_test_recorded_no_network", WebhookSigningSecret = Secret };
        var http = new StubStripeHttpClient();
        http.Responses["POST /v1/customers"] = """{"id":"cus_Rcontract0001","object":"customer"}""";
        http.Responses["GET /v1/subscriptions"] = """{"object":"list","data":[],"has_more":false,"url":"/v1/subscriptions"}""";
        stripe = new StripePaymentProvider(options, new StripeClient(apiKey: options.SecretKey, httpClient: http), NullLogger<StripePaymentProvider>.Instance);
    }

    protected override IPaymentProvider Provider => stripe;
    protected override void AdvanceClock(TimeSpan by) { }

    protected override (PaymentWebhookDelivery, string, PaymentEventType) SignedDelivery()
    {
        string body = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", "stripe-invoice-payment-failed.json"));
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Stripe-Signature"] = EventUtility.GenerateSignatureHeader(body, Secret, ReceivedAt.ToUnixTimeSeconds()) };
        return (new PaymentWebhookDelivery(body, headers, ReceivedAt), "evt_1QpaymentFailed0001", PaymentEventType.PaymentFailed);
    }
}

/// <summary>
/// The pay-by-approval template provider (task 28) against the shared contract, plus what a real mobile money
/// adapter must do: asynchronous outcomes in its own callback format, charged and settled amounts, declines.
/// </summary>
public sealed class FakeMobileMoneyProviderContractTests : PaymentProviderContractTests
{
    private readonly FixedClock clock = new(Now);
    private readonly FakeMobileMoneyProvider mobile;

    public FakeMobileMoneyProviderContractTests() => mobile = new FakeMobileMoneyProvider(new FakeMobileMoneyOptions(), clock);

    protected override IPaymentProvider Provider => mobile;
    protected override void AdvanceClock(TimeSpan by) => clock.Now += by;

    protected override (PaymentWebhookDelivery, string, PaymentEventType) SignedDelivery()
    {
        PaymentRequestSnapshot request = mobile.CreatePaymentRequestAsync(new PaymentRequestCreate(TenantId, "fmm_cus_1", "MOS-2", 20m, "USD", "x", null, "sig-1"), default).Result;
        FakeMobileMoneyCallback callback = mobile.Approve(request.Reference)!;
        string eventId = System.Text.Json.JsonDocument.Parse(callback.Body).RootElement.GetProperty("id").GetString()!;
        return (new PaymentWebhookDelivery(callback.Body, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { [FakeMobileMoneyProvider.SignatureHeader] = callback.Signature }, Now), eventId, PaymentEventType.PaymentRequestUpdated);
    }

    [Fact]
    public async Task Approval_and_decline_arrive_as_neutral_request_events_with_charged_and_settled_amounts()
    {
        PaymentRequestSnapshot request = await mobile.CreatePaymentRequestAsync(new PaymentRequestCreate(TenantId, "fmm_cus_1", "MOS-3", 100m, "UGX", "x", null, "a-1"), default);
        clock.Now = Now.AddMinutes(2);
        FakeMobileMoneyCallback approved = mobile.Approve(request.Reference)!;
        PaymentRequestSnapshot settled = (await mobile.ParseWebhookAsync(new PaymentWebhookDelivery(approved.Body,
            new Dictionary<string, string> { [FakeMobileMoneyProvider.SignatureHeader] = approved.Signature }, clock.Now), default)).Event!.PaymentRequest!;
        Assert.Equal((PaymentRequestState.Succeeded, 100m, 98.5m, "UGX", "fmm_cus_1"),
            (settled.State, settled.Charged!.Amount, settled.Settled!.Amount, settled.Settled.Currency, settled.CustomerReference!));
        Assert.Throws<PaymentProviderException>(() => mobile.Approve(request.Reference));

        PaymentRequestSnapshot other = await mobile.CreatePaymentRequestAsync(new PaymentRequestCreate(TenantId, "fmm_cus_1", "MOS-4", 5m, "KES", "x", null, "a-2"), default);
        mobile.Decline(other.Reference, "Insufficient funds.");
        PaymentRequestSnapshot? declined = await mobile.GetPaymentRequestAsync(other.Reference, default);
        Assert.Equal((PaymentRequestState.Failed, "Insufficient funds."), (declined!.State, declined.FailureReason!));
        await Assert.ThrowsAsync<PaymentProviderException>(() => mobile.CreatePaymentRequestAsync(
            new PaymentRequestCreate(TenantId, "fmm_cus_1", "MOS-5", 5m, "EUR", "x", null, "a-3"), default));
    }

    [Fact]
    public void Adapter_registrations_are_discovered_by_key_so_a_new_provider_needs_no_edit_to_existing_code()
    {
        IReadOnlyDictionary<string, IPaymentProviderRegistration> found = PaymentServiceCollectionExtensions.DiscoverRegistrations();
        Assert.Equal(["fake", "fake-mobile-money", "stripe"], found.Keys.Order(StringComparer.Ordinal).ToArray());
        // The whole footprint of the template provider: its folder holds the adapter and its registration.
        Type[] footprint = typeof(FakeMobileMoneyProvider).Assembly.GetTypes()
            .Where(x => x.Namespace == typeof(FakeMobileMoneyProvider).Namespace && !x.Name.StartsWith('<')).ToArray();
        Assert.Contains(typeof(FakeMobileMoneyRegistration), footprint);
        Assert.All(footprint, x => Assert.StartsWith("FakeMobileMoney", x.Name));
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// The Stripe adapter against recorded Stripe payloads (API version 2026-11-18.endive) signed with Stripe.net's
/// own signature utilities. A stub HTTP client answers API calls, so nothing reaches the network and no real
/// key is used.
/// </summary>
public sealed class StripePaymentProviderTests
{
    private const string Secret = "whsec_test_murimios_recorded_payloads";
    private static readonly DateTimeOffset ReceivedAt = DateTimeOffset.FromUnixTimeSeconds(1796313600 + 30);

    [Fact]
    public async Task Payment_failed_maps_to_a_neutral_event_with_provider_tax_and_subscription()
    {
        (StripePaymentProvider provider, _) = Create();
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(Signed("stripe-invoice-payment-failed.json"), CancellationToken.None);

        Assert.True(result.IsAccepted, result.RejectionReason);
        PaymentProviderEvent paymentEvent = result.Event!;
        Assert.Equal("stripe", paymentEvent.Provider);
        Assert.Equal("evt_1QpaymentFailed0001", paymentEvent.EventId);
        Assert.Equal(PaymentEventType.PaymentFailed, paymentEvent.Type);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796313600), paymentEvent.OccurredAt);
        Assert.Equal("cus_Rtest000001", paymentEvent.CustomerReference);
        Assert.Equal("sub_1Qsubscription01", paymentEvent.SubscriptionReference);
        PaymentInvoiceSnapshot invoice = paymentEvent.Invoice!;
        Assert.Equal(("in_1QinvoiceFailed01", "MUR-0001-0007", 28.75m, 3.75m, "USD", PaymentInvoiceState.Open),
            (invoice.Reference, invoice.Number, invoice.Total, invoice.Tax, invoice.Currency, invoice.State));
    }

    [Fact]
    public async Task Subscription_update_carries_the_item_period_state_and_plan_version()
    {
        (StripePaymentProvider provider, _) = Create();
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(Signed("stripe-subscription-updated.json"), CancellationToken.None);
        PaymentSubscriptionSnapshot subscription = result.Event!.Subscription!;
        Assert.Equal(PaymentEventType.SubscriptionUpdated, result.Event.Type);
        Assert.Equal(PaymentSubscriptionState.PastDue, subscription.State);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796310000), subscription.CurrentPeriodStartsAt);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798988400), subscription.CurrentPeriodEndsAt);
        Assert.Equal(Guid.Parse("0d3b2c1a-9f8e-4d7c-8b6a-222222222222"), subscription.PlanVersionId);
        Assert.Equal("price_1Qproducer01", subscription.PriceReference);
    }

    [Theory]
    [InlineData("stripe-invoice-paid.json", PaymentEventType.PaymentSucceeded)]
    [InlineData("stripe-subscription-deleted.json", PaymentEventType.SubscriptionCancelled)]
    public async Task Recorded_events_map_to_their_neutral_type(string file, PaymentEventType expected)
    {
        (StripePaymentProvider provider, _) = Create();
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(Signed(file), CancellationToken.None);
        Assert.Equal(expected, result.Event!.Type);
    }

    [Fact]
    public async Task Dispute_reads_the_charge_customer_through_the_api()
    {
        (StripePaymentProvider provider, StubStripeHttpClient http) = Create();
        http.Responses["GET /v1/charges/ch_1Qcharge0000001"] = """{"id":"ch_1Qcharge0000001","object":"charge","customer":"cus_Rtest000001","amount":2875,"currency":"usd"}""";
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(Signed("stripe-dispute-created.json"), CancellationToken.None);
        Assert.Equal(PaymentEventType.DisputeOpened, result.Event!.Type);
        Assert.Equal("cus_Rtest000001", result.Event.CustomerReference);
        Assert.Equal(28.75m, result.Event.Dispute!.Amount);
        Assert.Equal("fraudulent", result.Event.Dispute.Reason);
    }

    [Fact]
    public async Task Unhandled_event_types_are_verified_but_ignored()
    {
        (StripePaymentProvider provider, _) = Create();
        PaymentWebhookParseResult result = await provider.ParseWebhookAsync(Signed("stripe-customer-created.json"), CancellationToken.None);
        Assert.False(result.IsRejected);
        Assert.False(result.IsAccepted);
        Assert.Equal("customer.created", result.ProviderEventType);
    }

    [Fact]
    public async Task Bad_stale_or_missing_signatures_are_rejected()
    {
        (StripePaymentProvider provider, _) = Create();
        string body = Fixture("stripe-invoice-payment-failed.json");
        PaymentWebhookDelivery wrongSecret = Delivery(body, EventUtility.GenerateSignatureHeader(body, "whsec_someone_else", ReceivedAt.ToUnixTimeSeconds()));
        PaymentWebhookDelivery stale = Delivery(body, EventUtility.GenerateSignatureHeader(body, Secret, ReceivedAt.AddHours(-2).ToUnixTimeSeconds()));
        PaymentWebhookDelivery tampered = Delivery(body.Replace("2875", "1"), EventUtility.GenerateSignatureHeader(body, Secret, ReceivedAt.ToUnixTimeSeconds()));
        PaymentWebhookDelivery missing = new(body, new Dictionary<string, string>(), ReceivedAt);
        foreach (PaymentWebhookDelivery delivery in new[] { wrongSecret, stale, tampered, missing })
            Assert.True((await provider.ParseWebhookAsync(delivery, CancellationToken.None)).IsRejected);
    }

    [Fact]
    public async Task Checkout_uses_the_configured_price_and_tags_the_subscription_with_tenant_and_plan()
    {
        (StripePaymentProvider provider, StubStripeHttpClient http) = Create(new StripePriceMapping
        { PlanCode = "producer", PlanVersion = 1, Currency = "USD", PriceId = "price_1Qproducer01" });
        http.Responses["POST /v1/checkout/sessions"] = """{"id":"cs_test_1","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_1","expires_at":1796400000}""";

        PaymentRedirect redirect = await provider.StartCheckoutAsync(new PaymentCheckoutRequest(PaymentProviderContractTests_Plan.TenantId, "cus_Rtest000001",
            PaymentProviderContractTests_Plan.Plan, new Uri("https://app.murimios.test/billing/checkout/complete"), new Uri("https://app.murimios.test/billing"), "checkout-key-1"),
            CancellationToken.None);

        Assert.Equal("cs_test_1", redirect.SessionReference);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_1", redirect.Url.ToString());
        (string request, string body, string? idempotency) = Assert.Single(http.Requests);
        Assert.Equal("POST /v1/checkout/sessions", request);
        Assert.Equal("checkout-key-1", idempotency);
        string form = Uri.UnescapeDataString(body);
        Assert.Contains("line_items[0][price]=price_1Qproducer01", form);
        Assert.Contains("mode=subscription", form);
        Assert.Contains("subscription_data[metadata][murimios_plan_version_id]=0d3b2c1a-9f8e-4d7c-8b6a-222222222222", form);
        Assert.Contains("subscription_data[metadata][murimios_tenant_id]=6f4ddc7c-4b8f-4c06-9a52-111111111111", form);
        Assert.Contains("session_id={CHECKOUT_SESSION_ID}", form);
        Assert.DoesNotContain("card", form, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Without_a_mapping_the_price_is_found_by_lookup_key_and_checked_against_the_plan()
    {
        (StripePaymentProvider provider, StubStripeHttpClient http) = Create();
        http.Responses["GET /v1/prices"] = """{"object":"list","data":[{"id":"price_lookup","object":"price","currency":"usd","unit_amount":2500,"lookup_key":"murimios:producer:v1:usd:monthly"}],"has_more":false,"url":"/v1/prices"}""";
        http.Responses["POST /v1/checkout/sessions"] = """{"id":"cs_test_2","object":"checkout.session","url":"https://checkout.stripe.com/c/pay/cs_test_2"}""";
        await provider.StartCheckoutAsync(new PaymentCheckoutRequest(PaymentProviderContractTests_Plan.TenantId, "cus_1", PaymentProviderContractTests_Plan.Plan,
            new Uri("https://app.murimios.test/done"), new Uri("https://app.murimios.test/"), "k"), CancellationToken.None);
        Assert.Contains("lookup_keys[0]=murimios:producer:v1:usd:monthly", Uri.UnescapeDataString(http.RequestLog[0].Uri));

        http.Requests.Clear();
        http.RequestLog.Clear();
        await Assert.ThrowsAsync<PaymentProviderException>(() => provider.StartCheckoutAsync(new PaymentCheckoutRequest(PaymentProviderContractTests_Plan.TenantId, "cus_1",
            PaymentProviderContractTests_Plan.Plan with { Amount = 30m }, new Uri("https://app.murimios.test/done"), new Uri("https://app.murimios.test/"), "k2"), CancellationToken.None));
    }

    [Fact]
    public async Task Stripe_errors_surface_as_provider_exceptions_without_secrets()
    {
        (StripePaymentProvider provider, StubStripeHttpClient http) = Create();
        http.Failures["GET /v1/invoices/in_gone"] = (HttpStatusCode.NotFound, """{"error":{"type":"invalid_request_error","message":"No such invoice: 'in_gone'","code":"resource_missing"}}""");
        http.Failures["POST /v1/customers"] = (HttpStatusCode.Unauthorized, """{"error":{"type":"invalid_request_error","message":"Invalid API Key provided."}}""");
        Assert.Null(await provider.GetInvoiceAsync("in_gone", CancellationToken.None));
        PaymentProviderException error = await Assert.ThrowsAsync<PaymentProviderException>(() => provider.UpsertCustomerAsync(
            new PaymentCustomer(Guid.NewGuid(), "a@example.test", "A", "ZW"), CancellationToken.None));
        Assert.DoesNotContain("sk_test", error.Message);
    }

    [Theory]
    [InlineData(2875, "usd", 28.75)]
    [InlineData(150000, "ugx", 150000)]
    [InlineData(12500, "kwd", 12.5)]
    public void Minor_units_follow_stripe_currency_exponents(long minor, string currency, double expected)
    {
        Assert.Equal((decimal)expected, StripeEventMapperAccess.ToAmount(minor, currency));
        Assert.Equal(minor, StripeEventMapperAccess.ToMinorUnits((decimal)expected, currency));
    }

    [Fact]
    public void Options_refuse_missing_or_wrong_kind_of_keys()
    {
        Assert.Throws<InvalidOperationException>(() => new StripePaymentOptions { SecretKey = "pk_test_x", WebhookSigningSecret = Secret }.Validate());
        Assert.Throws<InvalidOperationException>(() => new StripePaymentOptions { SecretKey = "sk_test_x", WebhookSigningSecret = "" }.Validate());
        new StripePaymentOptions { SecretKey = "sk_test_x", WebhookSigningSecret = Secret }.Validate();
        Assert.DoesNotContain("sk_test_x", new StripePaymentOptions { SecretKey = "sk_test_x" }.ToString());
    }

    private static (StripePaymentProvider, StubStripeHttpClient) Create(params StripePriceMapping[] mappings)
    {
        var options = new StripePaymentOptions { SecretKey = "sk_test_recorded_no_network", WebhookSigningSecret = Secret, PriceMappings = mappings.ToList() };
        var http = new StubStripeHttpClient();
        var client = new StripeClient(apiKey: options.SecretKey, httpClient: http);
        return (new StripePaymentProvider(options, client, NullLogger<StripePaymentProvider>.Instance), http);
    }

    private static string Fixture(string name) => System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", name));

    private static PaymentWebhookDelivery Signed(string fixture)
    {
        string body = Fixture(fixture);
        return Delivery(body, EventUtility.GenerateSignatureHeader(body, Secret, ReceivedAt.ToUnixTimeSeconds()));
    }

    private static PaymentWebhookDelivery Delivery(string body, string signature)
        => new(body, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Stripe-Signature"] = signature }, ReceivedAt);
}

internal static class PaymentProviderContractTests_Plan
{
    public static readonly Guid TenantId = Guid.Parse("6f4ddc7c-4b8f-4c06-9a52-111111111111");
    public static readonly PaymentPlanPrice Plan = new(Guid.Parse("0d3b2c1a-9f8e-4d7c-8b6a-222222222222"), "producer", 1, BillingInterval.Monthly, 25m, "USD");
}

/// <summary>Answers Stripe API calls from canned JSON and records each request.</summary>
internal sealed class StubStripeHttpClient : IHttpClient
{
    public Dictionary<string, string> Responses { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, (HttpStatusCode Status, string Body)> Failures { get; } = new(StringComparer.Ordinal);
    public List<(string Request, string Body, string? Idempotency, string Uri)> RequestLog { get; } = [];
    public List<(string Request, string Body, string? Idempotency)> Requests { get; } = [];

    public async Task<StripeResponse> MakeRequestAsync(StripeRequest request, CancellationToken cancellationToken)
    {
        string key = $"{request.Method.Method} {request.Uri.AbsolutePath}";
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        string? idempotency = request.StripeHeaders.TryGetValue("Idempotency-Key", out string? value) ? value : null;
        Requests.Add((key, body, idempotency));
        RequestLog.Add((key, body, idempotency, request.Uri.ToString()));
        using var message = new HttpResponseMessage();
        if (Failures.TryGetValue(key, out var failure)) return new StripeResponse(failure.Status, message.Headers, failure.Body);
        if (Responses.TryGetValue(key, out string? json)) return new StripeResponse(HttpStatusCode.OK, message.Headers, json);
        return new StripeResponse(HttpStatusCode.NotFound, message.Headers, """{"error":{"type":"invalid_request_error","message":"Not recorded","code":"resource_missing"}}""");
    }

    public Task<StripeStreamedResponse> MakeStreamingRequestAsync(StripeRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("The payment adapter does not stream.");
}

/// <summary>Exposes the internal Stripe mapper's currency helpers to tests without referencing Stripe types.</summary>
internal static class StripeEventMapperAccess
{
    private static readonly Type Mapper = typeof(StripePaymentProvider).Assembly.GetType("EdgIQ.MurimiOS.Infrastructure.Payments.Stripe.StripeEventMapper", throwOnError: true)!;
    public static decimal ToAmount(long minor, string currency) => (decimal)Mapper.GetMethod("ToAmount")!.Invoke(null, [minor, currency])!;
    public static long ToMinorUnits(decimal amount, string currency) => (long)Mapper.GetMethod("ToMinorUnits")!.Invoke(null, [amount, currency])!;
}
