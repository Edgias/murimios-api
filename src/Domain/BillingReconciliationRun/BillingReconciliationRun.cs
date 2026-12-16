namespace EdgIQ.MurimiOS.Domain.BillingReconciliationRun;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum BillingReconciliationStatus { Running = 1, Completed = 2, Failed = 3 }

/// <summary>
/// One daily comparison of a tenant's provider state with its local subscriptions and invoices. It records
/// <see cref="BillingDiscrepancy"/> rows and never changes billing data.
/// </summary>
public sealed class BillingReconciliationRun : TenantEntity
{
    private BillingReconciliationRun() { }

    public BillingReconciliationRun(Guid id, string provider, DateOnly runDate, DateTimeOffset startedAt) : base(id)
    {
        Provider = TenantAccount.Code(provider, 40);
        RunDate = runDate;
        StartedAt = startedAt.ToUniversalTime();
        Status = BillingReconciliationStatus.Running;
    }

    public string Provider { get; private set; } = "";
    public DateOnly RunDate { get; private set; }
    public BillingReconciliationStatus Status { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public int SubscriptionsChecked { get; private set; }
    public int InvoicesChecked { get; private set; }
    public int DiscrepancyCount { get; private set; }
    public string? Error { get; private set; }

    public void Complete(DateTimeOffset at, int subscriptionsChecked, int invoicesChecked, int discrepancies)
    {
        if (Status != BillingReconciliationStatus.Running) throw new InvalidOperationException("The reconciliation run has already finished.");
        if (subscriptionsChecked < 0 || invoicesChecked < 0 || discrepancies < 0) throw new ArgumentOutOfRangeException(nameof(discrepancies));
        Status = BillingReconciliationStatus.Completed;
        CompletedAt = at.ToUniversalTime();
        SubscriptionsChecked = subscriptionsChecked;
        InvoicesChecked = invoicesChecked;
        DiscrepancyCount = discrepancies;
    }

    public void Fail(DateTimeOffset at, string error)
    {
        if (Status != BillingReconciliationStatus.Running) throw new InvalidOperationException("The reconciliation run has already finished.");
        Status = BillingReconciliationStatus.Failed;
        CompletedAt = at.ToUniversalTime();
        string text = string.IsNullOrWhiteSpace(error) ? "Unknown provider failure." : error.Trim();
        Error = text.Length <= 2_000 ? text : text[..2_000];
    }
}
