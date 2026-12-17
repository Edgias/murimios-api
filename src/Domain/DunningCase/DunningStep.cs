namespace EdgIQ.MurimiOS.Domain.DunningCase;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum DunningStepKind
{
    Opened = 1,
    PaymentRetryFailed = 2,
    ReminderSent = 3,
    Suspended = 4,
    Resolved = 5,
    Closed = 6
}

/// <summary>Append-only history of a dunning case.</summary>
public sealed class DunningStep : TenantEntity
{
    private DunningStep() { }

    public DunningStep(Guid id, Guid caseId, DunningStepKind kind, DateTimeOffset occurredAt, string detail, Guid? notificationDeliveryId = null) : base(id)
    {
        if (caseId == Guid.Empty || notificationDeliveryId == Guid.Empty) throw new ArgumentException("Dunning step references are invalid.");
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        CaseId = caseId;
        Kind = kind;
        OccurredAt = occurredAt.ToUniversalTime();
        Detail = TenantAccount.Text(detail, 1_000);
        NotificationDeliveryId = notificationDeliveryId;
    }

    public Guid CaseId { get; private set; }
    public DunningStepKind Kind { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public string Detail { get; private set; } = "";
    public Guid? NotificationDeliveryId { get; private set; }
}
