using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using EdgIQ.MurimiOS.Application.Payments.ReconcileBilling;
using EdgIQ.MurimiOS.Application.Payments.RunDunning;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Payments.Fake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingDiscrepancyKind = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingDiscrepancyKind;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using BillingReconciliationStatus = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingReconciliationStatus;
using DunningCaseStatus = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCaseStatus;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using ITenantContext = global::EdgIQ.MurimiOS.Application.Common.Abstractions.ITenantContext;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;
using PaymentWebhookEventStatus = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEventStatus;
using SaasPlanVersion = global::EdgIQ.MurimiOS.Domain.SaasPlanVersion.SaasPlanVersion;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;

/// <summary>
/// Neutral payment events driving the control-plane aggregates, and a failed payment walking the whole dunning
/// schedule with a fake clock. Uses the in-memory provider; the PostgreSQL path is covered by the opt-in
/// functional tests.
/// </summary>
public sealed class PaymentProcessingTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-01T08:00:00Z");
    private readonly Guid tenantId = Guid.NewGuid();
    private readonly FixedClock clock = new(Start);
    private readonly FakePaymentProvider provider;
    private readonly PlatformDbContext db;
    private readonly SaasPlanVersion plan;
    private readonly BillingAccount account;
    private int sequence;

    public PaymentProcessingTests()
    {
        provider = new FakePaymentProvider(new FakePaymentOptions(), clock);
        db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new Tenant(tenantId));
        plan = new SaasPlanVersion(Guid.NewGuid(), Guid.NewGuid(), "producer", "Producer", 1, BillingInterval.Monthly, 25m, "USD", Start.AddDays(-30), null, Start.AddDays(-30), "test");
        plan.Publish(Start.AddDays(-30));
        account = new BillingAccount(Guid.NewGuid(), "fake", "fake_cus_1", "billing@example.test", null, Start.AddDays(-30));
        db.SaasPlanVersions.Add(plan);
        db.BillingAccounts.Add(account);
        db.SaveChanges();
    }

    [Fact]
    public async Task Failed_payment_walks_reminders_then_suspends_and_payment_reactivates()
    {
        await ProcessAsync(SubscriptionEvent(PaymentSubscriptionState.Active, Start, Start.AddMonths(1)));
        var subscription = await db.TenantSubscriptions.SingleAsync();
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
        Assert.Equal(plan.Id, subscription.PlanVersionId);

        Assert.Equal(ProcessWebhookEventOutcome.Applied, (await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentFailed, PaymentInvoiceState.Open))).Outcome);
        var invoice = await db.BillingInvoices.SingleAsync();
        Assert.Equal((28.75m, 3.75m, 25m, subscription.Id), (invoice.Total, invoice.Tax, invoice.Subtotal, invoice.SubscriptionId!.Value));
        Assert.Equal(SubscriptionStatus.PastDue, subscription.Status);
        var dunning = await db.DunningCases.SingleAsync();
        Assert.Equal(Start.AddDays(14), dunning.GraceEndsAt);

        // A provider retry fails again: recorded on the same case, the schedule does not restart.
        clock.Now = Start.AddDays(1);
        await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentFailed, PaymentInvoiceState.Open));
        Assert.Equal(2, dunning.FailedAttempts);
        Assert.Single(await db.DunningCases.ToArrayAsync());

        var expected = new (double Days, int Reminders, int Suspended)[] { (1, 1, 0), (2, 0, 0), (3, 1, 0), (7, 1, 0), (13.9, 0, 0), (14, 0, 1), (20, 0, 0) };
        foreach ((double days, int reminders, int suspended) in expected)
        {
            clock.Now = Start.AddDays(days);
            RunDunningResult result = await RunDunningAsync();
            Assert.Equal((reminders, suspended), (result.RemindersSent, result.Suspended));
        }

        Assert.Equal(DunningCaseStatus.Suspended, dunning.Status);
        Assert.Equal(SubscriptionStatus.Suspended, subscription.Status);
        DunningStepKind[] steps = await db.DunningSteps.OrderBy(x => x.OccurredAt).ThenBy(x => x.Kind).Select(x => x.Kind).ToArrayAsync();
        Assert.Equal([DunningStepKind.Opened, DunningStepKind.PaymentRetryFailed, DunningStepKind.ReminderSent, DunningStepKind.ReminderSent,
            DunningStepKind.ReminderSent, DunningStepKind.Suspended], steps);
        string[] templates = await db.NotificationDeliveries.OrderBy(x => x.RequestedAt).Select(x => x.TemplateKey).ToArrayAsync();
        Assert.Equal([PaymentNotifications.ReminderTemplate, PaymentNotifications.ReminderTemplate, PaymentNotifications.ReminderTemplate,
            PaymentNotifications.SuspendedTemplate], templates);
        Assert.Equal(4, await db.OutboxMessages.CountAsync(x => x.Type == NotificationDeliveryRequests.OutboxType));

        clock.Now = Start.AddDays(21);
        await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentSucceeded, PaymentInvoiceState.Paid));
        Assert.Equal(BillingInvoiceStatus.Paid, invoice.Status);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
    }

    [Fact]
    public async Task Payment_inside_grace_resolves_dunning_before_any_suspension()
    {
        await ProcessAsync(SubscriptionEvent(PaymentSubscriptionState.Active, Start, Start.AddMonths(1)));
        await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentFailed, PaymentInvoiceState.Open));
        clock.Now = Start.AddDays(2);
        await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentSucceeded, PaymentInvoiceState.Paid));

        Assert.Equal(DunningCaseStatus.Resolved, (await db.DunningCases.SingleAsync()).Status);
        Assert.Equal(SubscriptionStatus.Active, (await db.TenantSubscriptions.SingleAsync()).Status);
        clock.Now = Start.AddDays(30);
        Assert.Equal(new RunDunningResult(0, 0), await RunDunningAsync());
    }

    [Fact]
    public async Task Events_are_applied_once_and_out_of_order_subscription_state_is_ignored()
    {
        PaymentWebhookEvent created = await StoreAsync(SubscriptionEvent(PaymentSubscriptionState.Active, Start, Start.AddMonths(1), occurredAt: Start.AddMinutes(10)));
        Assert.Equal(ProcessWebhookEventOutcome.Applied, (await Handler().Handle(new(created.Id), default)).Outcome);
        Assert.Equal(ProcessWebhookEventOutcome.AlreadyProcessed, (await Handler().Handle(new(created.Id), default)).Outcome);

        // Delivered late: a cancellation stamped before the state already applied.
        PaymentWebhookEvent stale = await StoreAsync(SubscriptionEvent(PaymentSubscriptionState.Cancelled, Start, Start.AddMonths(1), occurredAt: Start.AddMinutes(5)));
        Assert.Equal(ProcessWebhookEventOutcome.Ignored, (await Handler().Handle(new(stale.Id), default)).Outcome);
        Assert.Equal(PaymentWebhookEventStatus.Ignored, stale.Status);
        Assert.Equal(SubscriptionStatus.Active, (await db.TenantSubscriptions.SingleAsync()).Status);

        // The next period arrives: the subscription renews through its own lifecycle.
        await ProcessAsync(SubscriptionEvent(PaymentSubscriptionState.Active, Start.AddMonths(1), Start.AddMonths(2), occurredAt: Start.AddMonths(1)));
        Assert.Equal(Start.AddMonths(2), (await db.TenantSubscriptions.SingleAsync()).CurrentPeriodEndsAt);

        // Payment success that arrives before invoice.finalised creates the invoice from the event.
        await ProcessAsync(InvoiceEvent(PaymentEventType.PaymentSucceeded, PaymentInvoiceState.Paid));
        await ProcessAsync(InvoiceEvent(PaymentEventType.InvoiceFinalised, PaymentInvoiceState.Open));
        Assert.Equal(BillingInvoiceStatus.Paid, (await db.BillingInvoices.SingleAsync()).Status);

        await ProcessAsync(SubscriptionEvent(PaymentSubscriptionState.Cancelled, Start.AddMonths(1), Start.AddMonths(2), occurredAt: Start.AddMonths(1).AddDays(3)),
            PaymentEventType.SubscriptionCancelled);
        Assert.Equal(SubscriptionStatus.Cancelled, (await db.TenantSubscriptions.SingleAsync()).Status);
    }

    [Fact]
    public async Task Subscription_without_a_known_plan_is_not_created()
    {
        var unknown = SubscriptionEvent(PaymentSubscriptionState.Active, Start, Start.AddMonths(1));
        unknown = unknown with { Subscription = unknown.Subscription! with { PlanVersionId = Guid.NewGuid() } };
        Assert.Equal(ProcessWebhookEventOutcome.Ignored, (await ProcessAsync(unknown)).Outcome);
        Assert.Empty(await db.TenantSubscriptions.ToArrayAsync());
    }

    [Fact]
    public async Task Reconciliation_records_discrepancies_without_changing_billing_data()
    {
        await ProcessAsync(SubscriptionEvent(PaymentSubscriptionState.Active, Start, Start.AddMonths(1)));
        await ProcessAsync(InvoiceEvent(PaymentEventType.InvoiceFinalised, PaymentInvoiceState.Open));
        provider.Seed(new PaymentSubscriptionSnapshot("fake_sub_1", "fake_cus_1", PaymentSubscriptionState.PastDue, Start, Start.AddMonths(1).AddDays(1), null, null, null, null, plan.Id));
        provider.Seed(new PaymentSubscriptionSnapshot("fake_sub_unknown", "fake_cus_1", PaymentSubscriptionState.Active, Start, Start.AddMonths(1), null, null, null, null, null));
        provider.Seed(new PaymentInvoiceSnapshot("fake_in_1", "fake_cus_1", "fake_sub_1", "F-1", PaymentInvoiceState.Paid, 28.75m, 3.75m, 0m, "USD", Start, null, Start));

        var date = DateOnly.FromDateTime(Start.UtcDateTime);
        ReconcileBillingResult result = await Reconciler().Handle(new ReconcileBillingCommand(date), default);
        Assert.True(result.Ran);
        BillingDiscrepancyKind[] kinds = await db.BillingDiscrepancies.Select(x => x.Kind).OrderBy(x => x).ToArrayAsync();
        Assert.Equal([BillingDiscrepancyKind.SubscriptionMissingLocally, BillingDiscrepancyKind.SubscriptionStatusMismatch,
            BillingDiscrepancyKind.SubscriptionPeriodMismatch, BillingDiscrepancyKind.InvoiceStatusMismatch], kinds);
        var run = await db.BillingReconciliationRuns.SingleAsync();
        Assert.Equal((BillingReconciliationStatus.Completed, 1, 1, 4), (run.Status, run.SubscriptionsChecked, run.InvoicesChecked, run.DiscrepancyCount));
        Assert.Equal(SubscriptionStatus.Active, (await db.TenantSubscriptions.SingleAsync()).Status);
        Assert.Equal(BillingInvoiceStatus.Open, (await db.BillingInvoices.SingleAsync()).Status);

        Assert.False((await Reconciler().Handle(new ReconcileBillingCommand(date), default)).Ran);
    }

    private PaymentProviderEvent SubscriptionEvent(PaymentSubscriptionState state, DateTimeOffset periodStart, DateTimeOffset periodEnd,
        DateTimeOffset? occurredAt = null)
        => new("fake", $"evt_{++sequence}", PaymentEventType.SubscriptionUpdated, "subscription.updated", occurredAt ?? clock.Now, "fake_cus_1",
            Subscription: new PaymentSubscriptionSnapshot("fake_sub_1", "fake_cus_1", state, periodStart, periodEnd, null, null,
                state == PaymentSubscriptionState.Cancelled ? occurredAt : null, null, plan.Id));

    private PaymentProviderEvent InvoiceEvent(PaymentEventType type, PaymentInvoiceState state)
        => new("fake", $"evt_{++sequence}", type, type.ToString(), clock.Now, "fake_cus_1",
            new PaymentInvoiceSnapshot("fake_in_1", "fake_cus_1", "fake_sub_1", "F-1", state, 28.75m, 3.75m, state == PaymentInvoiceState.Paid ? 0 : 28.75m,
                "USD", Start, null, state == PaymentInvoiceState.Paid ? clock.Now : null));

    private async Task<ProcessWebhookEventResult> ProcessAsync(PaymentProviderEvent paymentEvent, PaymentEventType? type = null)
    {
        PaymentWebhookEvent record = await StoreAsync(type is null ? paymentEvent : paymentEvent with { Type = type.Value });
        return await Handler().Handle(new ProcessWebhookEventCommand(record.Id), default);
    }

    private async Task<PaymentWebhookEvent> StoreAsync(PaymentProviderEvent paymentEvent)
    {
        var record = new PaymentWebhookEvent(Guid.NewGuid(), "fake", paymentEvent.EventId, paymentEvent.Type, paymentEvent.ProviderEventType,
            paymentEvent.OccurredAt, clock.Now, PaymentEventJson.Serialize(paymentEvent), matched: true);
        db.PaymentWebhookEvents.Add(record);
        await db.SaveChangesAsync();
        return record;
    }

    private PaymentProviders Providers() => new([provider], Options.Create(new PaymentOptions { Provider = "fake" }));

    private ProcessWebhookEventHandler Handler() => new(db, new TenantDatabaseRoutingScope(), Providers(), clock, NullLogger<ProcessWebhookEventHandler>.Instance);

    private ReconcileBillingHandler Reconciler() => new(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), Providers(), clock, NullLogger<ReconcileBillingHandler>.Instance);

    private Task<RunDunningResult> RunDunningAsync() => new RunDunningHandler(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), new Protector(),
        Options.Create(new NotificationLinkOptions { BaseUrl = "https://app.murimios.test" }), Providers(), clock, NullLogger<RunDunningHandler>.Instance)
        .Handle(new RunDunningCommand(), default);

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class Protector : INotificationPayloadProtector
    {
        public string Protect(string plaintext) => "protected:" + plaintext;
        public string Unprotect(string protectedPayload) => protectedPayload["protected:".Length..];
    }
}
