using EdgIQ.MurimiOS.Domain.DunningCase;
using EdgIQ.MurimiOS.Domain.PaymentWebhookEvent;
using EdgIQ.MurimiOS.Domain.TenantSubscription;

namespace EdgIQ.MurimiOS.Domain.UnitTests;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;

public sealed class PaymentLifecycleTests
{
    private static readonly DateTimeOffset Opened = DateTimeOffset.Parse("2026-12-01T08:00:00Z");
    private static readonly TimeSpan[] Reminders = [TimeSpan.Zero, TimeSpan.FromDays(3), TimeSpan.FromDays(7)];

    [Fact]
    public void Dunning_case_walks_reminders_then_suspends_when_grace_ends()
    {
        DunningCase dunning = Open();
        Assert.Equal(Opened, dunning.NextActionAt);
        Assert.Equal(Opened.AddDays(14), dunning.GraceEndsAt);

        Assert.Equal(DunningAction.SendReminder, dunning.NextDue(Opened));
        dunning.RecordReminder(Opened);
        Assert.Equal(Opened.AddDays(3), dunning.NextActionAt);
        Assert.Equal(DunningAction.None, dunning.NextDue(Opened.AddDays(2)));

        dunning.RecordReminder(Opened.AddDays(3));
        dunning.RecordReminder(Opened.AddDays(7).AddMinutes(5));
        Assert.Equal(3, dunning.RemindersSent);
        Assert.Equal(dunning.GraceEndsAt, dunning.NextActionAt);
        Assert.Equal(DunningAction.None, dunning.NextDue(Opened.AddDays(13)));
        Assert.Throws<InvalidOperationException>(() => dunning.MarkSuspended(Opened.AddDays(13)));

        Assert.Equal(DunningAction.Suspend, dunning.NextDue(Opened.AddDays(14)));
        dunning.MarkSuspended(Opened.AddDays(14));
        Assert.Equal(DunningCaseStatus.Suspended, dunning.Status);
        Assert.Null(dunning.NextActionAt);
        Assert.Equal(DunningAction.None, dunning.NextDue(Opened.AddDays(30)));
    }

    [Fact]
    public void A_late_run_sends_one_reminder_for_every_overdue_offset()
    {
        DunningCase dunning = Open();
        dunning.RecordReminder(Opened.AddDays(8));
        Assert.Equal(3, dunning.RemindersSent);
        Assert.Equal(DunningAction.None, dunning.NextDue(Opened.AddDays(8)));
    }

    [Fact]
    public void Payment_resolves_the_case_and_stops_the_schedule()
    {
        DunningCase dunning = Open();
        dunning.RecordFailedAttempt();
        dunning.Resolve(Opened.AddDays(1));
        Assert.Equal(DunningCaseStatus.Resolved, dunning.Status);
        Assert.Equal(2, dunning.FailedAttempts);
        Assert.Equal(DunningAction.None, dunning.NextDue(Opened.AddDays(20)));
        Assert.Throws<InvalidOperationException>(() => dunning.RecordFailedAttempt());
    }

    [Fact]
    public void Dunning_schedule_must_fit_inside_the_grace_period()
    {
        Assert.Throws<ArgumentException>(() => new DunningCase(Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(), Opened,
            [TimeSpan.FromDays(15)], TimeSpan.FromDays(14)));
        Assert.Throws<ArgumentException>(() => new DunningCase(Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid(), Opened,
            [TimeSpan.FromDays(3), TimeSpan.FromDays(1)], TimeSpan.FromDays(14)));
    }

    [Fact]
    public void Subscription_ignores_provider_state_older_than_what_it_applied()
    {
        TenantSubscription subscription = new(Guid.NewGuid(), Guid.NewGuid(), Opened, Opened.AddMonths(1), null, "sub_1", Opened, "test");
        Assert.True(subscription.TryAcceptProviderState(Opened.AddMinutes(10)));
        Assert.False(subscription.TryAcceptProviderState(Opened.AddMinutes(5)));
        Assert.True(subscription.TryAcceptProviderState(Opened.AddMinutes(10)));
        Assert.Equal(Opened.AddMinutes(10), subscription.ProviderStateAt);
    }

    [Fact]
    public void Past_due_subscription_renews_without_becoming_active()
    {
        TenantSubscription subscription = new(Guid.NewGuid(), Guid.NewGuid(), Opened, Opened.AddMonths(1), Opened.AddDays(7), "sub_1", Opened, "test");
        subscription.Activate(Opened.AddDays(7));
        subscription.MarkPastDue("Payment failed.");
        subscription.Renew(Opened.AddMonths(1), Opened.AddMonths(2));
        Assert.Equal(SubscriptionStatus.PastDue, subscription.Status);
        Assert.Equal(Opened.AddMonths(2), subscription.CurrentPeriodEndsAt);
    }

    [Fact]
    public void Webhook_event_is_processed_once()
    {
        var record = new PaymentWebhookEvent(Guid.NewGuid(), "Stripe", "evt_1", PaymentEventType.PaymentFailed, "invoice.payment_failed",
            Opened, Opened, "{}", matched: true);
        Assert.Equal("stripe", record.Provider);
        record.MarkProcessed(Opened, "done");
        Assert.Throws<InvalidOperationException>(() => record.MarkIgnored(Opened, "again"));
        var unmatched = new PaymentWebhookEvent(Guid.NewGuid(), "stripe", "evt_2", PaymentEventType.PaymentFailed, "invoice.payment_failed",
            Opened, Opened, "{}", matched: false);
        Assert.Equal(PaymentWebhookEventStatus.Unmatched, unmatched.Status);
        Assert.False(unmatched.IsPending);
    }

    private static DunningCase Open() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Opened, Reminders, TimeSpan.FromDays(14));
}
