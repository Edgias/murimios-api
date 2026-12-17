using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Payments.PollPaymentRequests;
using EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using EdgIQ.MurimiOS.Application.Payments.RunDunning;
using EdgIQ.MurimiOS.Application.Payments.RunManagedRenewals;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using EdgIQ.MurimiOS.Application.Payments.StartCheckout;
using EdgIQ.MurimiOS.Application.SaasControlPlane.ChangeTenantPaymentProvider;
using EdgIQ.MurimiOS.Application.SaasControlPlane.RetirePaymentRoute;
using EdgIQ.MurimiOS.Application.SaasControlPlane.SetPaymentRoute;
using EdgIQ.MurimiOS.Domain.TenantMembership;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Payments.Fake;
using EdgIQ.MurimiOS.Infrastructure.Payments.FakeMobileMoney;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using DunningCaseStatus = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCaseStatus;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;
using PaymentWebhookEventStatus = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEventStatus;
using SaasPlanVersion = global::EdgIQ.MurimiOS.Domain.SaasPlanVersion.SaasPlanVersion;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

/// <summary>
/// Task 28 on the in-memory store: routing by country and currency, the tenant's provider and its history, and
/// the whole pay-by-approval cycle on <see cref="FakeMobileMoneyProvider"/> with a fake clock (first payment,
/// renewal request, reminder, expiry, new request, payment; and separately the road to suspension), including a
/// missing callback recovered by polling and a duplicate callback ignored.
/// </summary>
public sealed class ManagedPaymentTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-12-01T08:00:00Z");
    private readonly Guid tenantId = Guid.NewGuid();
    private readonly FixedClock clock = new(Start);
    private readonly FakePaymentProvider card;
    private readonly FakeMobileMoneyProvider mobile;
    private readonly FakeMobileMoneyOptions mobileOptions = new() { RequestLifetimeMinutes = 15, PollSeconds = 120 };
    private readonly PlatformDbContext db;
    private readonly SaasPlanVersion plan;
    private PaymentOptions options = new() { Provider = "fake", Providers = ["fake-mobile-money"] };

    public ManagedPaymentTests()
    {
        card = new FakePaymentProvider(new FakePaymentOptions(), clock);
        mobile = new FakeMobileMoneyProvider(mobileOptions, clock);
        db = new PlatformDbContext(new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new Tenant(tenantId));
        plan = new SaasPlanVersion(Guid.NewGuid(), Guid.NewGuid(), "producer", "Producer", 1, BillingInterval.Monthly, 25m, "USD", Start.AddDays(-30), null, Start.AddDays(-30), "test");
        plan.Publish(Start.AddDays(-30));
        db.SaasPlanVersions.Add(plan);
        db.SaveChanges();
    }

    [Fact]
    public async Task Routing_prefers_country_and_currency_then_country_then_currency_then_default_row_then_configuration()
    {
        db.PaymentRoutes.AddRange(
            Route("ZW", "USD", "fake-mobile-money"),
            Route("ZW", null, null),
            Route(null, "KES", "fake-mobile-money"));
        await db.SaveChangesAsync();
        PaymentProviders providers = Providers();

        Assert.Equal(("fake-mobile-money", PaymentRouteSource.Route), Pick(await PaymentRouting.RouteAsync(db, providers, "ZW", "USD", default)));
        Assert.Equal(((string?)null, PaymentRouteSource.Route), Pick(await PaymentRouting.RouteAsync(db, providers, "zw", "zwg", default)));
        Assert.Equal(("fake-mobile-money", PaymentRouteSource.Route), Pick(await PaymentRouting.RouteAsync(db, providers, "KE", "KES", default)));
        Assert.Equal(("fake", PaymentRouteSource.Configuration), Pick(await PaymentRouting.RouteAsync(db, providers, "US", "USD", default)));

        db.PaymentRoutes.Add(Route(null, null, "fake-mobile-money"));
        await db.SaveChangesAsync();
        Assert.Equal(("fake-mobile-money", PaymentRouteSource.DefaultRoute), Pick(await PaymentRouting.RouteAsync(db, providers, "US", "USD", default)));

        options = new PaymentOptions { Provider = "", Providers = ["fake"] };
        foreach (PaymentRoute route in db.PaymentRoutes.Where(x => x.CountryCode == null && x.Currency == null)) route.Retire(Start, "test", "Cleanup.");
        await db.SaveChangesAsync();
        Assert.Equal(((string?)null, PaymentRouteSource.None), Pick(await PaymentRouting.RouteAsync(db, Providers(), "US", "USD", default)));
    }

    [Fact]
    public async Task Operators_set_and_retire_routes_against_declared_capabilities_and_keep_history()
    {
        var set = new SetPaymentRouteHandler(db, new TenantDatabaseRoutingScope(), Providers(), new Actor(), clock);
        Assert.Equal("BadRequest", Kind(await set.Handle(new(new SetPaymentRouteRequest("US", null, "fake-mobile-money", "Not a mobile money market.")), default)));
        Assert.Equal("BadRequest", Kind(await set.Handle(new(new SetPaymentRouteRequest("ZW", null, "nope", "Unknown key.")), default)));
        Assert.Equal("Ok", Kind(await set.Handle(new(new SetPaymentRouteRequest("ZW", null, "fake-mobile-money", "Provider signed.")), default)));
        Assert.Equal("Conflict", Kind(await set.Handle(new(new SetPaymentRouteRequest("zw", null, "fake-mobile-money", "Again.")), default)));
        Assert.Equal("Ok", Kind(await set.Handle(new(new SetPaymentRouteRequest("ZW", null, null, "Provider contract paused.")), default)));

        PaymentRoute[] history = await db.PaymentRoutes.OrderBy(x => x.CreatedAt).ThenBy(x => x.RetiredAt == null).ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal(("fake-mobile-money", false), (history[0].Provider, history[0].IsActive));
        Assert.Equal(((string?)null, true), (history[1].Provider, history[1].IsActive));

        var retire = new RetirePaymentRouteHandler(db, new TenantDatabaseRoutingScope(), new Actor(), clock);
        Assert.Equal("Ok", Kind(await retire.Handle(new(new RetirePaymentRouteRequest("ZW", null, "Use the default.")), default)));
        Assert.Equal("NotFound", Kind(await retire.Handle(new(new RetirePaymentRouteRequest("ZW", null, "Again.")), default)));
        Assert.Empty(await db.PaymentRoutes.Where(x => x.RetiredAt == null).ToArrayAsync());
    }

    [Fact]
    public async Task A_country_without_a_provider_gets_a_clear_checkout_result_and_is_not_assigned()
    {
        await ProvisionAsync("ZW", "USD");
        db.PaymentRoutes.Add(Route("ZW", null, null));
        await db.SaveChangesAsync();

        UseCaseResult result = await Checkout().Handle(new StartCheckoutCommand(plan.Id, "billing@example.test"), default);
        Assert.Equal("Conflict", Kind(result));
        Assert.Equal("no_payment_provider_for_country", Body(result).GetProperty("code").GetString());
        Assert.Empty(await db.TenantPaymentProviders.ToArrayAsync());
        Assert.Empty(await db.BillingAccounts.ToArrayAsync());
    }

    [Fact]
    public async Task Routing_assigns_the_tenant_once_and_an_operator_change_keeps_history_and_in_flight_requests()
    {
        await ProvisionAsync("ZW", "USD");
        db.PaymentRoutes.Add(Route("ZW", null, "fake-mobile-money"));
        await db.SaveChangesAsync();

        UseCaseResult started = await Checkout().Handle(new StartCheckoutCommand(plan.Id, "billing@example.test"), default);
        Assert.Equal("Ok", Kind(started));
        var assignment = await db.TenantPaymentProviders.SingleAsync();
        Assert.Equal(("fake-mobile-money", TenantPaymentProviderSource.Routing, true), (assignment.Provider, assignment.Source, assignment.IsCurrent));

        // A later routing change does not move the tenant.
        foreach (PaymentRoute route in db.PaymentRoutes) route.Retire(Start, "test", "Moved.");
        db.PaymentRoutes.Add(Route("ZW", null, null));
        await db.SaveChangesAsync();
        Assert.Equal("Ok", Kind(await Checkout().Handle(new StartCheckoutCommand(plan.Id, null), default)));

        var change = new ChangeTenantPaymentProviderHandler(db, new TenantDatabaseRoutingScope(), Providers(), new Actor(), clock);
        Assert.Equal("BadRequest", Kind(await change.Handle(new(new ChangeTenantPaymentProviderRequest("fake-mobile-money", "")), default)));
        Assert.Equal("Conflict", Kind(await change.Handle(new(new ChangeTenantPaymentProviderRequest("fake-mobile-money", "Same.")), default)));
        clock.Now = Start.AddMinutes(1);
        UseCaseResult changed = await change.Handle(new(new ChangeTenantPaymentProviderRequest(null, "Invoice by hand for now.")), default);
        Assert.Equal("Ok", Kind(changed));
        Assert.Equal(1, Body(changed).GetProperty("pendingPaymentRequestsKept").GetInt32());

        var history = await db.TenantPaymentProviders.OrderBy(x => x.AssignedAt).ToArrayAsync();
        Assert.Equal(2, history.Length);
        Assert.Equal((Start.AddMinutes(1), "operator-1"), (history[0].EndedAt!.Value, history[0].EndedBy!));
        Assert.Equal(((string?)null, TenantPaymentProviderSource.Operator, "Invoice by hand for now."), (history[1].Provider, history[1].Source, history[1].Reason));
        Assert.Equal("fake-mobile-money", (await db.PaymentRequests.SingleAsync()).Provider);
        Assert.Equal("no_payment_provider_for_country",
            Body(await Checkout().Handle(new StartCheckoutCommand(plan.Id, null), default)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Mobile_money_renewal_cycle_requests_reminds_expires_requests_again_and_is_paid()
    {
        await ProvisionAsync("ZW", "USD");
        db.PaymentRoutes.Add(Route("ZW", null, "fake-mobile-money"));
        await db.SaveChangesAsync();

        // First payment: an invoice and a request; the subscription starts only when the payer approves.
        JsonElement started = Body(await Checkout().Handle(new StartCheckoutCommand(plan.Id, "billing@example.test"), default));
        string first = started.GetProperty("sessionReference").GetString()!;
        Assert.Equal("fake-mobile-money", started.GetProperty("provider").GetString());
        Assert.Empty(await db.TenantSubscriptions.ToArrayAsync());
        Assert.Equal(first, Body(await Checkout().Handle(new StartCheckoutCommand(plan.Id, null), default)).GetProperty("sessionReference").GetString());

        clock.Now = Start.AddMinutes(2);
        FakeMobileMoneyCallback callback = mobile.Approve(first)!;
        Assert.Equal(ProcessWebhookEventOutcome.Applied, (await DeliverAsync(callback)).Outcome);
        var subscription = await db.TenantSubscriptions.SingleAsync();
        Assert.Equal((SubscriptionStatus.Active, "fake-mobile-money", Start.AddMinutes(2).AddMonths(1)),
            (subscription.Status, subscription.ManagedRenewalProvider!, subscription.CurrentPeriodEndsAt));
        var firstInvoice = await db.BillingInvoices.SingleAsync();
        Assert.Equal((BillingInvoiceStatus.Paid, subscription.Id, 25m, "USD", 24.63m), (firstInvoice.Status, firstInvoice.SubscriptionId!.Value,
            firstInvoice.ChargedAmount!.Value, firstInvoice.ChargedCurrency!, firstInvoice.SettledAmount!.Value));
        // The same callback delivered again, and a later one for the same request, change nothing.
        Assert.Equal(ProcessWebhookEventOutcome.Ignored, (await DeliverAsync(mobile.Callback(first))).Outcome);

        // Period end: renewal invoice, dunning case and the first renewal request; access continues as past due.
        DateTimeOffset periodEnd = subscription.CurrentPeriodEndsAt;
        clock.Now = periodEnd.AddMinutes(1);
        Assert.Equal(new RunManagedRenewalsResult(1, 1, 0), await RenewAsync());
        Assert.Equal(SubscriptionStatus.PastDue, subscription.Status);
        Assert.Equal(periodEnd.AddMonths(1), subscription.CurrentPeriodEndsAt);
        var renewal = await db.BillingInvoices.SingleAsync(x => x.Status == BillingInvoiceStatus.Open);
        var dunning = await db.DunningCases.SingleAsync();
        Assert.Equal(renewal.Id, dunning.InvoiceId);
        Assert.Equal(new RunManagedRenewalsResult(0, 0, 0), await RenewAsync());

        // Reminder at day 0 goes out; a request is already pending so no second prompt.
        Assert.Equal(1, (await RunDunningAsync()).RemindersSent);
        Assert.Equal(1, await db.PaymentRequests.CountAsync(x => x.InvoiceId == renewal.Id));

        // The payer ignores it: the request expires and is recorded on the dunning case.
        clock.Now = periodEnd.AddMinutes(20);
        Assert.Equal(new PollPaymentRequestsResult(1, 0, 1), await PollAsync());
        Assert.Equal(2, dunning.FailedAttempts);

        // Day 3: the reminder also issues a new request.
        clock.Now = periodEnd.AddDays(3).AddMinutes(1);
        Assert.Equal(1, (await RunDunningAsync()).RemindersSent);
        var second = await db.PaymentRequests.SingleAsync(x => x.InvoiceId == renewal.Id && x.Status == PaymentRequestStatus.Pending);

        // The payer approves but the callback never arrives: polling finds the outcome.
        mobileOptions.SendCallbacks = false;
        Assert.Null(mobile.Approve(second.ProviderReference));
        clock.Now = clock.Now.AddMinutes(3);
        Assert.Equal(new PollPaymentRequestsResult(1, 1, 0), await PollAsync());
        Assert.Equal((BillingInvoiceStatus.Paid, DunningCaseStatus.Resolved, SubscriptionStatus.Active), (renewal.Status, dunning.Status, subscription.Status));

        // The late callback is acknowledged and ignored.
        Assert.Equal(ProcessWebhookEventOutcome.Ignored, (await DeliverAsync(mobile.Callback(second.ProviderReference))).Outcome);
        DunningStepKind[] steps = await db.DunningSteps.OrderBy(x => x.OccurredAt).ThenBy(x => x.Kind).Select(x => x.Kind).ToArrayAsync();
        Assert.Equal([DunningStepKind.Opened, DunningStepKind.ReminderSent, DunningStepKind.PaymentRetryFailed, DunningStepKind.ReminderSent, DunningStepKind.Resolved], steps);
        Assert.Equal(3, await db.PaymentRequests.CountAsync());
    }

    [Fact]
    public async Task Mobile_money_renewal_that_is_never_paid_is_suspended_at_the_end_of_grace()
    {
        await ProvisionAsync("ZW", "USD");
        db.PaymentRoutes.Add(Route("ZW", null, "fake-mobile-money"));
        await db.SaveChangesAsync();
        string first = Body(await Checkout().Handle(new StartCheckoutCommand(plan.Id, "billing@example.test"), default)).GetProperty("sessionReference").GetString()!;
        mobile.Approve(first);
        Assert.Equal(new PollPaymentRequestsResult(0, 0, 0), await PollAsync());
        clock.Now = Start.AddMinutes(3);
        Assert.Equal(new PollPaymentRequestsResult(1, 1, 0), await PollAsync());
        var subscription = await db.TenantSubscriptions.SingleAsync();

        DateTimeOffset periodEnd = subscription.CurrentPeriodEndsAt;
        clock.Now = periodEnd;
        await RenewAsync();
        int reminders = 0, suspended = 0, declined = 0;
        foreach (double day in new[] { 0, 0.5, 3, 3.5, 7, 7.5, 13.9, 14 })
        {
            clock.Now = periodEnd.AddDays(day);
            RunDunningResult result = await RunDunningAsync();
            reminders += result.RemindersSent;
            suspended += result.Suspended;
            foreach (var pending in await db.PaymentRequests.Where(x => x.Status == PaymentRequestStatus.Pending).ToArrayAsync())
            {
                mobile.Decline(pending.ProviderReference, "Insufficient funds.");
                declined++;
            }
            clock.Now = clock.Now.AddMinutes(5);
            await PollAsync();
        }
        Assert.Equal((3, 1), (reminders, suspended));
        Assert.Equal(SubscriptionStatus.Suspended, subscription.Status);
        Assert.Equal(DunningCaseStatus.Suspended, (await db.DunningCases.SingleAsync()).Status);
        Assert.Equal(3, declined);
        Assert.Equal(4, (await db.DunningCases.SingleAsync()).FailedAttempts);

        // While suspended, a checkout issues a request for the unpaid invoice; paying it reactivates.
        string again = Body(await Checkout().Handle(new StartCheckoutCommand(plan.Id, null), default)).GetProperty("sessionReference").GetString()!;
        Assert.Equal(ProcessWebhookEventOutcome.Applied, (await DeliverAsync(mobile.Approve(again)!)).Outcome);
        Assert.Equal(SubscriptionStatus.Active, subscription.Status);
    }

    [Fact]
    public async Task Webhooks_are_dispatched_by_provider_key_and_one_adapter_does_not_accept_another_adapters_callbacks()
    {
        Assert.Null(Providers().Find("stripe"));
        Assert.Same(mobile, Providers().Find("FAKE-MOBILE-MONEY"));
        PaymentRequestSnapshot request = await mobile.CreatePaymentRequestAsync(new PaymentRequestCreate(tenantId, "fmm_cus_1", "MOS-1", 10m, "USD", "x", null, "k"), default);
        FakeMobileMoneyCallback callback = mobile.Callback(request.Reference);
        var signed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [FakeMobileMoneyProvider.SignatureHeader] = callback.Signature };
        Assert.True((await card.ParseWebhookAsync(new PaymentWebhookDelivery(callback.Body, signed, clock.Now), default)).IsRejected);
        Assert.True((await mobile.ParseWebhookAsync(new PaymentWebhookDelivery(callback.Body, signed, clock.Now), default)).IsAccepted);
    }

    private static PaymentRoute Route(string? country, string? currency, string? provider)
        => new(Guid.NewGuid(), country, currency, provider, "Test route.", Start.AddDays(-1), "test");

    private static (string?, PaymentRouteSource) Pick(PaymentRouteDecision decision) => (decision.Provider, decision.Source);

    private async Task ProvisionAsync(string country, string currency)
    {
        db.TenantAccounts.Add(new TenantAccount(Guid.NewGuid(), "Murimi Farms", "Murimi", $"murimi-{tenantId:N}", country, currency, "Africa/Harare", Start.AddDays(-40), "test"));
        await db.SaveChangesAsync();
    }

    private PaymentProviders Providers() => new([card, mobile], Options.Create(options));

    private StartCheckoutHandler Checkout() => new(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), Providers(),
        Options.Create(new NotificationLinkOptions { BaseUrl = "https://app.murimios.test" }), clock, NullLogger<StartCheckoutHandler>.Instance);

    private async Task<ProcessWebhookEventResult> DeliverAsync(FakeMobileMoneyCallback callback)
    {
        PaymentWebhookParseResult parsed = await mobile.ParseWebhookAsync(new PaymentWebhookDelivery(callback.Body,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [FakeMobileMoneyProvider.SignatureHeader] = callback.Signature }, clock.Now), default);
        Assert.True(parsed.IsAccepted);
        PaymentProviderEvent paymentEvent = parsed.Event!;
        var record = new PaymentWebhookEvent(Guid.NewGuid(), mobile.Name, paymentEvent.EventId, paymentEvent.Type, paymentEvent.ProviderEventType,
            paymentEvent.OccurredAt, clock.Now, PaymentEventJson.Serialize(paymentEvent), matched: true);
        db.PaymentWebhookEvents.Add(record);
        await db.SaveChangesAsync();
        ProcessWebhookEventResult result = await new ProcessWebhookEventHandler(db, new TenantDatabaseRoutingScope(), Providers(), clock,
            NullLogger<ProcessWebhookEventHandler>.Instance).Handle(new ProcessWebhookEventCommand(record.Id), default);
        Assert.NotEqual(PaymentWebhookEventStatus.Received, record.Status);
        return result;
    }

    private Task<RunManagedRenewalsResult> RenewAsync() => new RunManagedRenewalsHandler(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), Providers(),
        clock, NullLogger<RunManagedRenewalsHandler>.Instance).Handle(new RunManagedRenewalsCommand(), default);

    private Task<PollPaymentRequestsResult> PollAsync() => new PollPaymentRequestsHandler(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), Providers(),
        clock, NullLogger<PollPaymentRequestsHandler>.Instance).Handle(new PollPaymentRequestsCommand(), default);

    private Task<RunDunningResult> RunDunningAsync() => new RunDunningHandler(db, new Tenant(tenantId), new TenantDatabaseRoutingScope(), new Protector(),
        Options.Create(new NotificationLinkOptions { BaseUrl = "https://app.murimios.test" }), Providers(), clock, NullLogger<RunDunningHandler>.Instance)
        .Handle(new RunDunningCommand(), default);

    private static string Kind(UseCaseResult result) => result.Accept(new KindReader());

    private static JsonElement Body(UseCaseResult result) => result.Accept(new BodyReader());

    private sealed class KindReader : IUseCaseResultVisitor<string>
    {
        public string Visit<T>(ValueResult<T> result) => result.Kind;
        public string Visit(ContentResult result) => result.Kind;
    }

    private sealed class BodyReader : IUseCaseResultVisitor<JsonElement>
    {
        public JsonElement Visit<T>(ValueResult<T> result) => JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        public JsonElement Visit(ContentResult result) => default;
    }

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "operator-1";
        public Guid? MembershipId => null;
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.Owner;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class Protector : INotificationPayloadProtector
    {
        public string Protect(string plaintext) => "protected:" + plaintext;
        public string Unprotect(string protectedPayload) => protectedPayload["protected:".Length..];
    }
}
