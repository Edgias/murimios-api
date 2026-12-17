namespace EdgIQ.MurimiOS.Domain.DunningCase;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum DunningCaseStatus
{
    Open = 1,
    /// <summary>The invoice was paid.</summary>
    Resolved = 2,
    /// <summary>The grace period ended and the subscription was suspended.</summary>
    Suspended = 3,
    /// <summary>Closed without payment or suspension (subscription cancelled, invoice voided).</summary>
    Closed = 4
}

public enum DunningAction { None = 0, SendReminder = 1, Suspend = 2 }

/// <summary>
/// Chases one unpaid invoice after a failed payment: reminders at fixed offsets from the first failure,
/// then suspension when the grace period ends. The schedule is copied when the case opens so a later
/// configuration change does not move an open case. Every step is recorded as a <see cref="DunningStep"/>.
/// </summary>
public sealed class DunningCase : TenantEntity
{
    private DunningCase() { }

    public DunningCase(Guid id, Guid invoiceId, Guid? subscriptionId, Guid billingAccountId, DateTimeOffset openedAt,
        IReadOnlyCollection<TimeSpan> reminderOffsets, TimeSpan gracePeriod) : base(id)
    {
        if (invoiceId == Guid.Empty || subscriptionId == Guid.Empty || billingAccountId == Guid.Empty)
            throw new ArgumentException("Dunning invoice, subscription, or billing account is invalid.");
        int[] hours = reminderOffsets.Select(x => (int)Math.Round(x.TotalHours)).ToArray();
        int graceHours = (int)Math.Round(gracePeriod.TotalHours);
        if (graceHours < 1 || hours.Any(x => x < 0 || x >= graceHours) || hours.Distinct().Count() != hours.Length || !hours.SequenceEqual(hours.Order()))
            throw new ArgumentException("Dunning reminders must be distinct, ascending and inside the grace period.");
        InvoiceId = invoiceId;
        SubscriptionId = subscriptionId;
        BillingAccountId = billingAccountId;
        OpenedAt = openedAt.ToUniversalTime();
        ReminderOffsetHours = hours;
        GraceEndsAt = OpenedAt.AddHours(graceHours);
        Status = DunningCaseStatus.Open;
        FailedAttempts = 1;
        NextActionAt = ComputeNextActionAt();
    }

    public Guid InvoiceId { get; private set; }
    public Guid? SubscriptionId { get; private set; }
    public Guid BillingAccountId { get; private set; }
    public DunningCaseStatus Status { get; private set; }
    public DateTimeOffset OpenedAt { get; private set; }
    public DateTimeOffset GraceEndsAt { get; private set; }
    public int[] ReminderOffsetHours { get; private set; } = [];
    public int RemindersSent { get; private set; }
    public int FailedAttempts { get; private set; }
    public DateTimeOffset? NextActionAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? ClosedReason { get; private set; }

    public bool IsOpen => Status == DunningCaseStatus.Open;

    /// <summary>What the schedule asks for at <paramref name="now"/>. Suspension wins once grace has ended.</summary>
    public DunningAction NextDue(DateTimeOffset now)
    {
        if (!IsOpen) return DunningAction.None;
        if (now >= GraceEndsAt) return DunningAction.Suspend;
        return RemindersSent < ReminderOffsetHours.Length && OpenedAt.AddHours(ReminderOffsetHours[RemindersSent]) <= now
            ? DunningAction.SendReminder
            : DunningAction.None;
    }

    /// <summary>
    /// Records that a reminder went out. Reminders whose time has also passed (the worker was down) are
    /// counted as covered by this one, so a late run sends one email rather than a burst.
    /// </summary>
    public void RecordReminder(DateTimeOffset now)
    {
        if (NextDue(now) != DunningAction.SendReminder) throw new InvalidOperationException("No dunning reminder is due.");
        while (RemindersSent < ReminderOffsetHours.Length && OpenedAt.AddHours(ReminderOffsetHours[RemindersSent]) <= now) RemindersSent++;
        NextActionAt = ComputeNextActionAt();
    }

    public void RecordFailedAttempt()
    {
        if (!IsOpen) throw new InvalidOperationException("Only an open dunning case records payment attempts.");
        FailedAttempts++;
    }

    public void MarkSuspended(DateTimeOffset now)
    {
        if (NextDue(now) != DunningAction.Suspend) throw new InvalidOperationException("The grace period has not ended.");
        Finish(DunningCaseStatus.Suspended, now, "Grace period ended without payment.");
    }

    public void Resolve(DateTimeOffset now) => Finish(DunningCaseStatus.Resolved, now, "Invoice paid.");

    public void Close(DateTimeOffset now, string reason) => Finish(DunningCaseStatus.Closed, now, reason);

    private void Finish(DunningCaseStatus status, DateTimeOffset now, string reason)
    {
        if (!IsOpen) throw new InvalidOperationException("The dunning case is already closed.");
        Status = status;
        ClosedAt = now.ToUniversalTime();
        ClosedReason = TenantAccount.Text(reason, 1_000);
        NextActionAt = null;
    }

    private DateTimeOffset ComputeNextActionAt() => RemindersSent < ReminderOffsetHours.Length
        ? OpenedAt.AddHours(ReminderOffsetHours[RemindersSent])
        : GraceEndsAt;
}
