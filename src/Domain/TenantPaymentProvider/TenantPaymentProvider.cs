using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.TenantPaymentProvider;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum TenantPaymentProviderSource
{
    /// <summary>Chosen by the routing table at the tenant's first checkout.</summary>
    Routing = 1,
    /// <summary>Set explicitly by a platform operator.</summary>
    Operator = 2
}

/// <summary>
/// The payment provider serving one tenant (task 28). A tenant has at most one current row; a change ends it
/// and adds the next, so the rows are the audited history. A row with no <see cref="Provider"/> records an
/// operator's decision that the tenant has no payment provider and is invoiced manually.
/// </summary>
public sealed class TenantPaymentProvider : TenantEntity
{
    private TenantPaymentProvider() { }

    public TenantPaymentProvider(Guid id, string? provider, TenantPaymentProviderSource source, string reason, DateTimeOffset assignedAt, string assignedBy)
        : base(id)
    {
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source));
        Provider = string.IsNullOrWhiteSpace(provider) ? null : TenantAccount.Code(provider, 40);
        Source = source;
        Reason = TenantAccount.Text(reason, 1_000);
        AssignedAt = assignedAt.ToUniversalTime();
        AssignedBy = TenantAccount.Text(assignedBy, 240);
    }

    public string? Provider { get; private set; }
    public TenantPaymentProviderSource Source { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTimeOffset AssignedAt { get; private set; }
    public string AssignedBy { get; private set; } = "";
    public DateTimeOffset? EndedAt { get; private set; }
    public string? EndedBy { get; private set; }

    public bool IsCurrent => EndedAt is null;

    public void End(DateTimeOffset at, string by)
    {
        if (!IsCurrent) throw new InvalidOperationException("The payment provider assignment has already ended.");
        if (at < AssignedAt) throw new ArgumentException("An assignment cannot end before it started.");
        EndedAt = at.ToUniversalTime();
        EndedBy = TenantAccount.Text(by, 240);
    }
}
