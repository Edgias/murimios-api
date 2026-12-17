using EdgIQ.MurimiOS.Application.Common.Payments;
using Stripe;

namespace EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;

/// <summary>Translates Stripe objects into the neutral payment port types. Nothing Stripe-typed leaves this folder.</summary>
internal static class StripeEventMapper
{
    public const string ProviderName = "stripe";
    public const string TenantMetadataKey = "murimios_tenant_id";
    public const string PlanVersionMetadataKey = "murimios_plan_version_id";

    // https://docs.stripe.com/currencies#zero-decimal and #three-decimal
    private static readonly HashSet<string> ZeroDecimal = new(StringComparer.OrdinalIgnoreCase)
        { "bif", "clp", "djf", "gnf", "jpy", "kmf", "krw", "mga", "pyg", "rwf", "ugx", "vnd", "vuv", "xaf", "xof", "xpf" };
    private static readonly HashSet<string> ThreeDecimal = new(StringComparer.OrdinalIgnoreCase) { "bhd", "jod", "kwd", "omr", "tnd" };

    public static decimal ToAmount(long minorUnits, string currency) => ZeroDecimal.Contains(currency) ? minorUnits
        : ThreeDecimal.Contains(currency) ? minorUnits / 1000m : minorUnits / 100m;

    public static long ToMinorUnits(decimal amount, string currency) => (long)decimal.Round(
        ZeroDecimal.Contains(currency) ? amount : ThreeDecimal.Contains(currency) ? amount * 1000m : amount * 100m, MidpointRounding.AwayFromZero);

    public static PaymentWebhookParseResult Map(Event stripeEvent, string? disputeCustomer)
    {
        DateTimeOffset occurredAt = new DateTimeOffset(DateTime.SpecifyKind(stripeEvent.Created, DateTimeKind.Utc));
        object? data = stripeEvent.Data?.Object;
        PaymentProviderEvent? mapped = (stripeEvent.Type, data) switch
        {
            (EventTypes.CustomerSubscriptionCreated or EventTypes.CustomerSubscriptionUpdated or EventTypes.CustomerSubscriptionPaused
                or EventTypes.CustomerSubscriptionResumed, Subscription subscription) =>
                Event(stripeEvent, PaymentEventType.SubscriptionUpdated, occurredAt, subscription.CustomerId, subscription: ToSnapshot(subscription)),
            (EventTypes.CustomerSubscriptionDeleted, Subscription subscription) =>
                Event(stripeEvent, PaymentEventType.SubscriptionCancelled, occurredAt, subscription.CustomerId, subscription: ToSnapshot(subscription)),
            (EventTypes.InvoiceFinalized, Invoice invoice) =>
                Event(stripeEvent, PaymentEventType.InvoiceFinalised, occurredAt, invoice.CustomerId, invoice: ToSnapshot(invoice, null)),
            (EventTypes.InvoicePaid, Invoice invoice) =>
                Event(stripeEvent, PaymentEventType.PaymentSucceeded, occurredAt, invoice.CustomerId, invoice: ToSnapshot(invoice, occurredAt)),
            (EventTypes.InvoicePaymentFailed, Invoice invoice) =>
                Event(stripeEvent, PaymentEventType.PaymentFailed, occurredAt, invoice.CustomerId, invoice: ToSnapshot(invoice, null)),
            (EventTypes.ChargeDisputeCreated, Dispute dispute) =>
                Event(stripeEvent, PaymentEventType.DisputeOpened, occurredAt, disputeCustomer, dispute: new PaymentDisputeSnapshot(
                    dispute.Id, disputeCustomer, ToAmount(dispute.Amount, dispute.Currency), dispute.Currency.ToUpperInvariant(), dispute.Reason ?? "unknown")),
            _ => null
        };
        return mapped is null ? PaymentWebhookParseResult.Ignored(stripeEvent.Id, stripeEvent.Type) : PaymentWebhookParseResult.Accepted(mapped);
    }

    private static PaymentProviderEvent Event(Event stripeEvent, PaymentEventType type, DateTimeOffset occurredAt, string? customer,
        PaymentInvoiceSnapshot? invoice = null, PaymentSubscriptionSnapshot? subscription = null, PaymentDisputeSnapshot? dispute = null)
        => new(ProviderName, stripeEvent.Id, type, stripeEvent.Type, occurredAt, customer, invoice, subscription, dispute);

    public static PaymentSubscriptionSnapshot ToSnapshot(Subscription subscription)
    {
        // Since API version 2025-03-31 the billing period lives on the subscription items.
        SubscriptionItem? item = subscription.Items?.Data?.FirstOrDefault();
        DateTimeOffset start = Utc(item?.CurrentPeriodStart ?? subscription.StartDate);
        DateTimeOffset end = Utc(item?.CurrentPeriodEnd ?? subscription.StartDate);
        Guid? planVersion = subscription.Metadata is { } metadata && metadata.TryGetValue(PlanVersionMetadataKey, out string? value)
            && Guid.TryParse(value, out Guid parsed) ? parsed : null;
        return new PaymentSubscriptionSnapshot(subscription.Id, subscription.CustomerId, ToState(subscription.Status), start, end,
            subscription.TrialEnd is { } trial ? Utc(trial) : null,
            subscription.CancelAt is { } cancelAt ? Utc(cancelAt) : null,
            subscription.EndedAt is { } ended ? Utc(ended) : null,
            item?.Price?.Id, planVersion);
    }

    public static PaymentInvoiceSnapshot ToSnapshot(Invoice invoice, DateTimeOffset? paidAt)
    {
        string currency = invoice.Currency ?? "usd";
        long tax = invoice.TotalTaxes?.Sum(x => x.Amount) ?? 0;
        return new PaymentInvoiceSnapshot(
            invoice.Id,
            invoice.CustomerId,
            invoice.Parent?.SubscriptionDetails?.SubscriptionId,
            string.IsNullOrWhiteSpace(invoice.Number) ? null : invoice.Number,
            invoice.Status switch
            {
                "draft" => PaymentInvoiceState.Draft,
                "paid" => PaymentInvoiceState.Paid,
                "void" => PaymentInvoiceState.Void,
                "uncollectible" => PaymentInvoiceState.Uncollectible,
                _ => PaymentInvoiceState.Open
            },
            ToAmount(invoice.Total, currency),
            ToAmount(tax, currency),
            ToAmount(invoice.AmountDue, currency),
            currency.ToUpperInvariant(),
            Utc(invoice.EffectiveAt ?? invoice.Created),
            invoice.DueDate is { } due ? Utc(due) : null,
            invoice.Status == "paid" ? paidAt : null,
            // Stripe reports what it collected in the invoice currency; settlement (net of fees) is on the balance transaction, not read here.
            invoice.Status == "paid" ? new PaymentMoney(ToAmount(invoice.AmountPaid, currency), currency.ToUpperInvariant()) : null);
    }

    public static PaymentSubscriptionState ToState(string? status) => status switch
    {
        "trialing" => PaymentSubscriptionState.Trialing,
        "active" => PaymentSubscriptionState.Active,
        "past_due" => PaymentSubscriptionState.PastDue,
        "unpaid" => PaymentSubscriptionState.Unpaid,
        "paused" => PaymentSubscriptionState.Paused,
        "canceled" => PaymentSubscriptionState.Cancelled,
        _ => PaymentSubscriptionState.Incomplete
    };

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
