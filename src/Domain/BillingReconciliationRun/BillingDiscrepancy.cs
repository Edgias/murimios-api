namespace EdgIQ.MurimiOS.Domain.BillingReconciliationRun;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum BillingDiscrepancyKind
{
    SubscriptionMissingLocally = 1,
    SubscriptionMissingAtProvider = 2,
    SubscriptionStatusMismatch = 3,
    SubscriptionPeriodMismatch = 4,
    InvoiceMissingAtProvider = 5,
    InvoiceStatusMismatch = 6,
    InvoiceTotalMismatch = 7
}

/// <summary>A difference between provider and local billing state found by reconciliation. Append-only.</summary>
public sealed class BillingDiscrepancy : TenantEntity
{
    private BillingDiscrepancy() { }

    public BillingDiscrepancy(Guid id, Guid runId, BillingDiscrepancyKind kind, Guid? localId, string? providerReference,
        string? localValue, string? providerValue, DateTimeOffset detectedAt) : base(id)
    {
        if (runId == Guid.Empty || localId == Guid.Empty) throw new ArgumentException("Discrepancy references are invalid.");
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (localId is null && string.IsNullOrWhiteSpace(providerReference)) throw new ArgumentException("A discrepancy needs a local id or a provider reference.");
        RunId = runId;
        Kind = kind;
        LocalId = localId;
        ProviderReference = Optional(providerReference, 200);
        LocalValue = Optional(localValue, 400);
        ProviderValue = Optional(providerValue, 400);
        DetectedAt = detectedAt.ToUniversalTime();
    }

    public Guid RunId { get; private set; }
    public BillingDiscrepancyKind Kind { get; private set; }
    public Guid? LocalId { get; private set; }
    public string? ProviderReference { get; private set; }
    public string? LocalValue { get; private set; }
    public string? ProviderValue { get; private set; }
    public DateTimeOffset DetectedAt { get; private set; }

    private static string? Optional(string? value, int maximum)
    {
        string text = TenantAccount.Optional(value, maximum);
        return text.Length == 0 ? null : text;
    }
}
