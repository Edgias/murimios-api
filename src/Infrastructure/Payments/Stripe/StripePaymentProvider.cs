using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.Extensions.Logging;
using Stripe;
using Stripe.Checkout;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;

/// <summary>
/// The Stripe adapter for <see cref="IPaymentProvider"/>, using the official Stripe.net library. Checkout and
/// the customer portal are Stripe-hosted, so card data never reaches MurimiOS. This folder is the only place
/// that may reference Stripe.net (an architecture test enforces it).
/// </summary>
public sealed class StripePaymentProvider : IPaymentProvider
{
    private readonly IStripeClient client;
    private readonly StripePaymentOptions options;
    private readonly ILogger<StripePaymentProvider> logger;

    public StripePaymentProvider(StripePaymentOptions options, IStripeClient client, ILogger<StripePaymentProvider> logger)
    {
        this.options = options;
        this.client = client;
        this.logger = logger;
    }

    public static IStripeClient CreateClient(StripePaymentOptions options, HttpClient httpClient)
        => new StripeClient(apiKey: options.SecretKey, httpClient: new SystemNetHttpClient(httpClient),
            apiBase: string.IsNullOrWhiteSpace(options.ApiBase) ? null : options.ApiBase);

    public string Name => StripeEventMapper.ProviderName;

    /// <summary>
    /// Card subscriptions renewed by Stripe. Countries and currencies are not restricted here: which markets the
    /// Stripe account serves is decided by the routing table (task 28).
    /// </summary>
    public PaymentProviderCapabilities Capabilities { get; } = new([], [], [PaymentMethodKind.Card],
        AutomaticRecurring: true, HostedCheckout: true, CustomerPortal: true, Refunds: true, PaymentRequests: false, StatusPollInterval: null);

    public Task<PaymentRequestSnapshot> CreatePaymentRequestAsync(PaymentRequestCreate request, CancellationToken cancellationToken)
        => throw new PaymentProviderException("Stripe renews subscriptions automatically and takes no payment requests.");

    public Task<PaymentRequestSnapshot?> GetPaymentRequestAsync(string reference, CancellationToken cancellationToken)
        => Task.FromResult<PaymentRequestSnapshot?>(null);

    public Task<string> UpsertCustomerAsync(PaymentCustomer customer, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        var metadata = new Dictionary<string, string> { [StripeEventMapper.TenantMetadataKey] = customer.TenantId.ToString() };
        var service = new CustomerService(client);
        if (customer.ExistingReference is { } existing)
            return (await service.UpdateAsync(existing, new CustomerUpdateOptions { Email = customer.Email, Name = customer.Name, Metadata = metadata },
                cancellationToken: cancellationToken)).Id;
        return (await service.CreateAsync(new CustomerCreateOptions
        {
            Email = customer.Email,
            Name = customer.Name,
            Address = new AddressOptions { Country = customer.CountryCode },
            Metadata = metadata
        }, new RequestOptions { IdempotencyKey = $"murimios-customer-{customer.TenantId:N}" }, cancellationToken)).Id;
    }, "create the customer");

    public Task<PaymentRedirect> StartCheckoutAsync(PaymentCheckoutRequest request, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        string price = await ResolvePriceAsync(request.Plan, cancellationToken);
        var metadata = new Dictionary<string, string>
        {
            [StripeEventMapper.TenantMetadataKey] = request.TenantId.ToString(),
            [StripeEventMapper.PlanVersionMetadataKey] = request.Plan.PlanVersionId.ToString()
        };
        Session session = await new SessionService(client).CreateAsync(new SessionCreateOptions
        {
            Mode = "subscription",
            Customer = request.CustomerReference,
            ClientReferenceId = request.TenantId.ToString(),
            LineItems = [new SessionLineItemOptions { Price = price, Quantity = 1 }],
            SuccessUrl = AppendSessionPlaceholder(request.SuccessUrl),
            CancelUrl = request.CancelUrl.ToString(),
            Metadata = metadata,
            SubscriptionData = new SessionSubscriptionDataOptions { Metadata = metadata }
        }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return Redirect(session);
    }, "start checkout");

    public Task<PaymentRedirect> StartSetupAsync(PaymentSetupRequest request, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        Session session = await new SessionService(client).CreateAsync(new SessionCreateOptions
        {
            Mode = "setup",
            Customer = request.CustomerReference,
            Currency = request.Currency.ToLowerInvariant(),
            ClientReferenceId = request.TenantId.ToString(),
            SuccessUrl = AppendSessionPlaceholder(request.SuccessUrl),
            CancelUrl = request.CancelUrl.ToString(),
            Metadata = new Dictionary<string, string> { [StripeEventMapper.TenantMetadataKey] = request.TenantId.ToString() }
        }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return Redirect(session);
    }, "start a payment-method setup");

    public Task<PaymentRedirect> OpenCustomerPortalAsync(string customerReference, Uri returnUrl, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        var session = await new global::Stripe.BillingPortal.SessionService(client).CreateAsync(
            new global::Stripe.BillingPortal.SessionCreateOptions { Customer = customerReference, ReturnUrl = returnUrl.ToString() }, cancellationToken: cancellationToken);
        return new PaymentRedirect(session.Id, new Uri(session.Url), null);
    }, "open the customer portal");

    public Task<PaymentSubscriptionSnapshot> ChangeSubscriptionAsync(string subscriptionReference, PaymentPlanPrice plan, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        var service = new SubscriptionService(client);
        Subscription current = await service.GetAsync(subscriptionReference, cancellationToken: cancellationToken);
        string itemId = current.Items.Data.Single().Id;
        string price = await ResolvePriceAsync(plan, cancellationToken);
        Subscription updated = await service.UpdateAsync(subscriptionReference, new SubscriptionUpdateOptions
        {
            Items = [new SubscriptionItemOptions { Id = itemId, Price = price }],
            ProrationBehavior = "create_prorations",
            Metadata = new Dictionary<string, string> { [StripeEventMapper.PlanVersionMetadataKey] = plan.PlanVersionId.ToString() }
        }, cancellationToken: cancellationToken);
        return StripeEventMapper.ToSnapshot(updated);
    }, "change the subscription");

    public Task<PaymentSubscriptionSnapshot> CancelSubscriptionAsync(string subscriptionReference, bool atPeriodEnd, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        var service = new SubscriptionService(client);
        Subscription result = atPeriodEnd
            ? await service.UpdateAsync(subscriptionReference, new SubscriptionUpdateOptions { CancelAtPeriodEnd = true }, cancellationToken: cancellationToken)
            : await service.CancelAsync(subscriptionReference, new SubscriptionCancelOptions(), cancellationToken: cancellationToken);
        return StripeEventMapper.ToSnapshot(result);
    }, "cancel the subscription");

    public Task<PaymentSubscriptionSnapshot?> GetSubscriptionAsync(string subscriptionReference, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        try
        {
            return (PaymentSubscriptionSnapshot?)StripeEventMapper.ToSnapshot(await new SubscriptionService(client).GetAsync(subscriptionReference, cancellationToken: cancellationToken));
        }
        catch (StripeException exception) when (exception.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }, "read the subscription");

    public Task<IReadOnlyList<PaymentSubscriptionSnapshot>> ListSubscriptionsAsync(string customerReference, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        var result = new List<PaymentSubscriptionSnapshot>();
        await foreach (Subscription subscription in new SubscriptionService(client).ListAutoPagingAsync(
            new SubscriptionListOptions { Customer = customerReference, Status = "all", Limit = 100 }, cancellationToken: cancellationToken))
            result.Add(StripeEventMapper.ToSnapshot(subscription));
        return (IReadOnlyList<PaymentSubscriptionSnapshot>)result;
    }, "list subscriptions");

    public Task<PaymentInvoiceSnapshot?> GetInvoiceAsync(string invoiceReference, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        try
        {
            return (PaymentInvoiceSnapshot?)StripeEventMapper.ToSnapshot(await new InvoiceService(client).GetAsync(invoiceReference, cancellationToken: cancellationToken), null);
        }
        catch (StripeException exception) when (exception.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }, "read the invoice");

    public Task<PaymentRefund> RefundAsync(PaymentRefundRequest request, CancellationToken cancellationToken) => CallAsync(async () =>
    {
        InvoicePayment? payment = null;
        await foreach (InvoicePayment candidate in new InvoicePaymentService(client).ListAutoPagingAsync(
            new InvoicePaymentListOptions { Invoice = request.InvoiceReference, Status = "paid" }, cancellationToken: cancellationToken))
        {
            payment = candidate;
            break;
        }
        if (payment?.Payment is not { } paid) throw new PaymentProviderException("The invoice has no settled payment to refund.");
        Refund refund = await new RefundService(client).CreateAsync(new RefundCreateOptions
        {
            PaymentIntent = paid.PaymentIntentId,
            Charge = paid.PaymentIntentId is null ? paid.ChargeId : null,
            Amount = request.Amount is { } amount ? StripeEventMapper.ToMinorUnits(amount, request.Currency) : null,
            Metadata = new Dictionary<string, string> { ["murimios_reason"] = request.Reason }
        }, new RequestOptions { IdempotencyKey = request.IdempotencyKey }, cancellationToken);
        return new PaymentRefund(refund.Id, StripeEventMapper.ToAmount(refund.Amount, refund.Currency), refund.Currency.ToUpperInvariant(), refund.Status);
    }, "refund the invoice");

    public async Task<PaymentWebhookParseResult> ParseWebhookAsync(PaymentWebhookDelivery delivery, CancellationToken cancellationToken)
    {
        if (!delivery.Headers.TryGetValue("Stripe-Signature", out string? signature) || string.IsNullOrWhiteSpace(signature))
            return PaymentWebhookParseResult.Rejected("The Stripe-Signature header is missing.");
        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(delivery.Body, signature, options.WebhookSigningSecret, options.WebhookToleranceSeconds,
                delivery.ReceivedAt.ToUnixTimeSeconds(), throwOnApiVersionMismatch: false);
        }
        catch (StripeException exception)
        {
            return PaymentWebhookParseResult.Rejected(exception.Message);
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or Newtonsoft.Json.JsonException or ArgumentException)
        {
            return PaymentWebhookParseResult.Rejected("The webhook body is not a Stripe event.");
        }

        string? disputeCustomer = null;
        if (stripeEvent.Type == EventTypes.ChargeDisputeCreated && stripeEvent.Data?.Object is Dispute { ChargeId: { } chargeId })
        {
            try
            {
                disputeCustomer = (await new ChargeService(client).GetAsync(chargeId, cancellationToken: cancellationToken)).CustomerId;
            }
            catch (StripeException exception)
            {
                logger.LogWarning("Could not read Stripe charge {ChargeId} for dispute event {EventId}: {Reason}", chargeId, stripeEvent.Id, exception.Message);
            }
        }
        return StripeEventMapper.Map(stripeEvent, disputeCustomer);
    }

    private async Task<string> ResolvePriceAsync(PaymentPlanPrice plan, CancellationToken cancellationToken)
    {
        StripePriceMapping? mapping = options.PriceMappings
            .Where(x => string.Equals(x.PlanCode, plan.PlanCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Currency, plan.Currency, StringComparison.OrdinalIgnoreCase)
                && (x.PlanVersion is null || x.PlanVersion == plan.PlanVersion)
                && (x.Interval is null || x.Interval == plan.Interval))
            .OrderByDescending(x => x.PlanVersion.HasValue).ThenByDescending(x => x.Interval.HasValue)
            .FirstOrDefault();
        if (mapping is not null) return mapping.PriceId;
        if (!options.UseLookupKeys) throw new PaymentProviderException($"No Stripe price is mapped for plan {plan.PlanCode} v{plan.PlanVersion} in {plan.Currency}.");

        string lookupKey = LookupKey(plan);
        StripeList<Price> prices = await new PriceService(client).ListAsync(
            new PriceListOptions { LookupKeys = [lookupKey], Active = true, Limit = 1 }, cancellationToken: cancellationToken);
        Price? price = prices.Data.FirstOrDefault();
        if (price is null) throw new PaymentProviderException($"No active Stripe price has lookup key {lookupKey}.");
        if (!string.Equals(price.Currency, plan.Currency, StringComparison.OrdinalIgnoreCase)
            || price.UnitAmount != StripeEventMapper.ToMinorUnits(plan.Amount, plan.Currency))
            throw new PaymentProviderException($"Stripe price {price.Id} does not match the plan amount and currency.");
        return price.Id;
    }

    public static string LookupKey(PaymentPlanPrice plan)
        => $"murimios:{plan.PlanCode}:v{plan.PlanVersion}:{plan.Currency}:{plan.Interval}".ToLowerInvariant();

    private static PaymentRedirect Redirect(Session session)
        => new(session.Id, new Uri(session.Url), session.ExpiresAt == default ? null : new DateTimeOffset(DateTime.SpecifyKind(session.ExpiresAt, DateTimeKind.Utc)));

    private static string AppendSessionPlaceholder(Uri url)
        => url + (string.IsNullOrEmpty(url.Query) ? "?" : "&") + "session_id={CHECKOUT_SESSION_ID}";

    private static async Task<T> CallAsync<T>(Func<Task<T>> call, string action)
    {
        try
        {
            return await call();
        }
        catch (StripeException exception)
        {
            // Stripe error messages never contain the API key; the request log link is left out.
            throw new PaymentProviderException($"Stripe could not {action}: {exception.StripeError?.Message ?? exception.Message}", exception);
        }
    }
}
