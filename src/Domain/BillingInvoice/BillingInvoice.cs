using EdgIQ.MurimiOS.Domain.Common;



namespace EdgIQ.MurimiOS.Domain.BillingInvoice;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public sealed class BillingInvoice : TenantEntity
{
    private BillingInvoice() { }

    public BillingInvoice(Guid id, Guid billingAccountId, Guid? subscriptionId, string invoiceNumber,
        string? providerInvoiceReference, decimal subtotal, decimal tax, decimal total, string currency,
        DateTimeOffset issuedAt, DateTimeOffset dueAt) : base(id)
    {
        if (billingAccountId == Guid.Empty || subscriptionId == Guid.Empty || subtotal < 0 || tax < 0 || total != subtotal + tax || dueAt < issuedAt)
            throw new ArgumentException("Invoice account, totals, or dates are invalid.");
        BillingAccountId = billingAccountId;
        SubscriptionId = subscriptionId;
        InvoiceNumber = TenantAccount.Text(invoiceNumber, 120);
        ProviderInvoiceReference = NullIfEmpty(providerInvoiceReference, 200);
        Subtotal = subtotal;
        Tax = tax;
        Total = total;
        Currency = TenantAccount.Currency(currency);
        IssuedAt = issuedAt.ToUniversalTime();
        DueAt = dueAt.ToUniversalTime();
        Status = BillingInvoiceStatus.Open;
    }

    public Guid BillingAccountId { get; private set; }
    public Guid? SubscriptionId { get; private set; }
    public string InvoiceNumber { get; private set; } = "";
    public string? ProviderInvoiceReference { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal Tax { get; private set; }
    public decimal Total { get; private set; }
    public string Currency { get; private set; } = "";
    public BillingInvoiceStatus Status { get; private set; }
    public DateTimeOffset IssuedAt { get; private set; }
    public DateTimeOffset DueAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? StatusReason { get; private set; }
    /// <summary>What the provider reports it charged the payer. Kept beside <see cref="Total"/>, never merged into it.</summary>
    public decimal? ChargedAmount { get; private set; }
    public string? ChargedCurrency { get; private set; }
    /// <summary>What the provider reports it settled to the merchant (after fees, possibly in another currency).</summary>
    public decimal? SettledAmount { get; private set; }
    public string? SettledCurrency { get; private set; }

    /// <summary>True when the provider charged a different amount or currency than the invoice.</summary>
    public bool ChargedDiffers => ChargedAmount is { } charged
        && (charged != Total || !string.Equals(ChargedCurrency, Currency, StringComparison.Ordinal));

    /// <summary>Records the provider-reported amounts. Values already recorded are kept; differences are not reconciled away.</summary>
    public void RecordProviderAmounts(decimal? chargedAmount, string? chargedCurrency, decimal? settledAmount, string? settledCurrency)
    {
        if (chargedAmount < 0 || settledAmount < 0) throw new ArgumentException("Provider amounts cannot be negative.");
        if (chargedAmount is { } charged && ChargedAmount is null)
        {
            ChargedAmount = charged;
            ChargedCurrency = TenantAccount.Currency(chargedCurrency ?? Currency);
        }
        if (settledAmount is { } settled && SettledAmount is null)
        {
            SettledAmount = settled;
            SettledCurrency = TenantAccount.Currency(settledCurrency ?? ChargedCurrency ?? Currency);
        }
    }

    /// <summary>Links an invoice issued before its subscription existed (a first pay-by-approval payment).</summary>
    public void AttachSubscription(Guid subscriptionId)
    {
        if (subscriptionId == Guid.Empty) throw new ArgumentException("A subscription id is required.");
        if (SubscriptionId is { } current && current != subscriptionId) throw new InvalidOperationException("The invoice already belongs to another subscription.");
        SubscriptionId = subscriptionId;
    }

    public void MarkPaid(DateTimeOffset at) { if (Status != BillingInvoiceStatus.Open) throw new InvalidOperationException("Only an open invoice can be paid."); Status = BillingInvoiceStatus.Paid; PaidAt = at.ToUniversalTime(); ClosedAt = PaidAt; }
    public void Void(DateTimeOffset at, string reason) { if (Status is BillingInvoiceStatus.Paid or BillingInvoiceStatus.Void) throw new InvalidOperationException("Paid or void invoices cannot be voided."); Status = BillingInvoiceStatus.Void; ClosedAt = at.ToUniversalTime(); StatusReason = TenantAccount.Text(reason, 1_000); }
    public void MarkUncollectible(DateTimeOffset at, string reason) { if (Status != BillingInvoiceStatus.Open) throw new InvalidOperationException("Only an open invoice can become uncollectible."); Status = BillingInvoiceStatus.Uncollectible; ClosedAt = at.ToUniversalTime(); StatusReason = TenantAccount.Text(reason, 1_000); }

    private static string? NullIfEmpty(string? value, int maximum)
    { string text = TenantAccount.Optional(value, maximum); return text.Length == 0 ? null : text; }
}
