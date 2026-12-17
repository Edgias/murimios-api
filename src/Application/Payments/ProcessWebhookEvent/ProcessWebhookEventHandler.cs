using System.Globalization;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.Payments.ProcessWebhookEvent;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using DunningCaseStatus = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCaseStatus;
using DunningStep = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStep;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using PaymentEventType = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentEventType;
using PaymentWebhookEvent = global::EdgIQ.MurimiOS.Domain.PaymentWebhookEvent.PaymentWebhookEvent;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;

public sealed record ProcessWebhookEventCommand(Guid EventRecordId) : IRequest<ProcessWebhookEventResult>;

public enum ProcessWebhookEventOutcome { Missing = 1, AlreadyProcessed = 2, Applied = 3, Ignored = 4 }

public sealed record ProcessWebhookEventResult(ProcessWebhookEventOutcome Outcome, string? Detail = null);

/// <summary>
/// Applies one stored neutral payment event to the existing control-plane aggregates: invoices are created,
/// paid or chased; subscriptions are created, renewed, marked past due, reactivated or cancelled through
/// their own lifecycle methods. Runs in the Worker inside the owning tenant's scope; the outbox retries it on
/// failure and a processed event is never applied twice.
/// </summary>
public sealed class ProcessWebhookEventHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, PaymentProviders providers,
    TimeProvider time, ILogger<ProcessWebhookEventHandler> logger) : IRequestHandler<ProcessWebhookEventCommand, ProcessWebhookEventResult>
{
    public async Task<ProcessWebhookEventResult> Handle(ProcessWebhookEventCommand message, CancellationToken cancellationToken)
    {
        using IDisposable control = routing.EnterControlPlane();
        PaymentWebhookEvent? record = await db.PaymentWebhookEvents.SingleOrDefaultAsync(x => x.Id == message.EventRecordId, cancellationToken);
        if (record is null) return new(ProcessWebhookEventOutcome.Missing);
        if (!record.IsPending) return new(ProcessWebhookEventOutcome.AlreadyProcessed, record.Outcome);

        PaymentProviderEvent paymentEvent = PaymentEventJson.Deserialize(record.PayloadJson);
        DateTimeOffset now = time.GetUtcNow();
        (bool applied, string detail) = paymentEvent.Type switch
        {
            PaymentEventType.SubscriptionUpdated => await SubscriptionUpdatedAsync(paymentEvent, record.Provider, now, cancellationToken),
            PaymentEventType.SubscriptionCancelled => await SubscriptionCancelledAsync(paymentEvent, now, cancellationToken),
            PaymentEventType.InvoiceFinalised => await InvoiceFinalisedAsync(paymentEvent, record.Provider, cancellationToken),
            PaymentEventType.PaymentSucceeded => await PaymentSucceededAsync(paymentEvent, record.Provider, now, cancellationToken),
            PaymentEventType.PaymentFailed => await PaymentFailedAsync(paymentEvent, record.Provider, now, cancellationToken),
            PaymentEventType.DisputeOpened => DisputeOpened(paymentEvent),
            PaymentEventType.PaymentRequestUpdated => await PaymentRequestUpdatedAsync(paymentEvent, record.Provider, now, cancellationToken),
            _ => (false, $"Unsupported payment event type {paymentEvent.Type}.")
        };
        if (applied) record.MarkProcessed(now, detail);
        else record.MarkIgnored(now, detail);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Payment event {EventId} ({EventType}) {Outcome}: {Detail}", paymentEvent.EventId, paymentEvent.Type,
            applied ? "applied" : "ignored", detail);
        return new(applied ? ProcessWebhookEventOutcome.Applied : ProcessWebhookEventOutcome.Ignored, detail);
    }

    private async Task<(bool, string)> SubscriptionUpdatedAsync(PaymentProviderEvent paymentEvent, string provider, DateTimeOffset now, CancellationToken ct)
    {
        PaymentSubscriptionSnapshot? snapshot = paymentEvent.Subscription;
        if (snapshot is null) return (false, "The event carries no subscription.");
        TenantSubscription? local = await db.TenantSubscriptions.SingleOrDefaultAsync(x => x.ProviderSubscriptionReference == snapshot.Reference, ct);
        if (local is null) return await CreateSubscriptionAsync(paymentEvent, snapshot, provider, now, ct);
        if (!local.TryAcceptProviderState(paymentEvent.OccurredAt))
            return (false, "Older than the provider state already applied to the subscription.");
        return (true, await ApplyStateAsync(local, snapshot, now, ct));
    }

    private async Task<(bool, string)> CreateSubscriptionAsync(PaymentProviderEvent paymentEvent, PaymentSubscriptionSnapshot snapshot, string provider,
        DateTimeOffset now, CancellationToken ct)
    {
        if (snapshot.State is PaymentSubscriptionState.Incomplete or PaymentSubscriptionState.Cancelled)
            return (false, $"The provider subscription is {snapshot.State}; nothing to create.");
        if (snapshot.PlanVersionId is not { } planVersionId) return (false, "The provider subscription does not name a MurimiOS plan version.");
        if (!await db.SaasPlanVersions.AnyAsync(x => x.Id == planVersionId, ct)) return (false, "The plan version named by the provider subscription does not exist.");

        TenantSubscription[] replaced = await db.TenantSubscriptions.Where(x => x.Status == SubscriptionStatus.Trialing
            || x.Status == SubscriptionStatus.Active || x.Status == SubscriptionStatus.PastDue || x.Status == SubscriptionStatus.Suspended).ToArrayAsync(ct);
        foreach (TenantSubscription previous in replaced) previous.Cancel(now, $"Replaced by provider subscription {snapshot.Reference}.");

        DateTimeOffset? trialEndsAt = snapshot.State == PaymentSubscriptionState.Trialing
            && snapshot.TrialEndsAt > snapshot.CurrentPeriodStartsAt && snapshot.TrialEndsAt <= snapshot.CurrentPeriodEndsAt
            ? snapshot.TrialEndsAt : null;
        var subscription = new TenantSubscription(Guid.NewGuid(), planVersionId, snapshot.CurrentPeriodStartsAt, snapshot.CurrentPeriodEndsAt,
            trialEndsAt, snapshot.Reference, now, $"payments:{provider}");
        subscription.TryAcceptProviderState(paymentEvent.OccurredAt);
        db.TenantSubscriptions.Add(subscription);
        string state = await ApplyStateAsync(subscription, snapshot, now, ct);
        return (true, $"Created subscription {subscription.Id} for plan version {planVersionId}" + (replaced.Length > 0 ? $", replacing {replaced.Length}" : "") + $"; {state}");
    }

    private async Task<string> ApplyStateAsync(TenantSubscription local, PaymentSubscriptionSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        if (local.Status is SubscriptionStatus.Cancelled or SubscriptionStatus.Expired)
            return $"Subscription is already {local.Status}; provider state {snapshot.State} not applied.";
        var notes = new List<string>();
        switch (snapshot.State)
        {
            case PaymentSubscriptionState.Active or PaymentSubscriptionState.Trialing:
                if (local.Status is SubscriptionStatus.PastDue or SubscriptionStatus.Suspended
                    || (local.Status == SubscriptionStatus.Trialing && snapshot.State == PaymentSubscriptionState.Active))
                {
                    local.Activate(now);
                    notes.Add("activated");
                }
                RenewIfAdvanced(local, snapshot, notes);
                break;
            case PaymentSubscriptionState.PastDue or PaymentSubscriptionState.Unpaid:
                RenewIfAdvanced(local, snapshot, notes);
                if (local.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing)
                {
                    local.MarkPastDue("The payment provider reports an unpaid invoice.");
                    notes.Add("marked past due");
                }
                break;
            case PaymentSubscriptionState.Paused:
                if (local.Status != SubscriptionStatus.Suspended)
                {
                    local.Suspend("Paused at the payment provider.");
                    notes.Add("suspended");
                }
                break;
            case PaymentSubscriptionState.Cancelled:
                local.Cancel(snapshot.EndedAt ?? now, "Cancelled at the payment provider.");
                notes.Add("cancelled");
                notes.Add(await CloseDunningAsync(local.Id, now, "Subscription cancelled at the payment provider.", ct));
                break;
        }
        if (snapshot.State != PaymentSubscriptionState.Cancelled && snapshot.CancelAt is { } cancelAt
            && local.CancelAt != cancelAt.ToUniversalTime() && cancelAt >= local.StartsAt
            && local.Status is not (SubscriptionStatus.Cancelled or SubscriptionStatus.Expired))
        {
            local.ScheduleCancellation(cancelAt);
            notes.Add($"cancellation scheduled for {cancelAt:O}");
        }
        notes.RemoveAll(string.IsNullOrEmpty);
        return notes.Count == 0 ? $"Provider state {snapshot.State} already reflected." : $"Subscription {string.Join(", ", notes)}.";
    }

    private static void RenewIfAdvanced(TenantSubscription local, PaymentSubscriptionSnapshot snapshot, List<string> notes)
    {
        if (local.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue
            && snapshot.CurrentPeriodStartsAt >= local.CurrentPeriodEndsAt && snapshot.CurrentPeriodEndsAt > snapshot.CurrentPeriodStartsAt)
        {
            local.Renew(snapshot.CurrentPeriodStartsAt, snapshot.CurrentPeriodEndsAt);
            notes.Add($"renewed to {snapshot.CurrentPeriodEndsAt:O}");
        }
    }

    private async Task<(bool, string)> SubscriptionCancelledAsync(PaymentProviderEvent paymentEvent, DateTimeOffset now, CancellationToken ct)
    {
        string? reference = paymentEvent.Subscription?.Reference;
        TenantSubscription? local = reference is null ? null
            : await db.TenantSubscriptions.SingleOrDefaultAsync(x => x.ProviderSubscriptionReference == reference, ct);
        if (local is null) return (false, "No local subscription has this provider reference.");
        if (local.Status is SubscriptionStatus.Cancelled or SubscriptionStatus.Expired) return (false, $"Subscription is already {local.Status}.");
        local.TryAcceptProviderState(paymentEvent.OccurredAt);
        local.Cancel(paymentEvent.Subscription?.EndedAt ?? now, "Cancelled at the payment provider.");
        string dunning = await CloseDunningAsync(local.Id, now, "Subscription cancelled at the payment provider.", ct);
        return (true, "Subscription cancelled." + (dunning.Length > 0 ? " " + dunning : ""));
    }

    private async Task<(bool, string)> InvoiceFinalisedAsync(PaymentProviderEvent paymentEvent, string provider, CancellationToken ct)
    {
        (BillingInvoice? invoice, bool created) = await EnsureInvoiceAsync(paymentEvent, provider, ct);
        if (invoice is null) return (false, "No billing account matches the invoice customer.");
        return created ? (true, $"Recorded invoice {invoice.InvoiceNumber}.") : (false, $"Invoice {invoice.InvoiceNumber} is already recorded.");
    }

    private async Task<(bool, string)> PaymentSucceededAsync(PaymentProviderEvent paymentEvent, string provider, DateTimeOffset now, CancellationToken ct)
    {
        (BillingInvoice? invoice, _) = await EnsureInvoiceAsync(paymentEvent, provider, ct);
        if (invoice is null) return (false, "No billing account matches the invoice customer.");
        if (invoice.Status == BillingInvoiceStatus.Paid) return (false, $"Invoice {invoice.InvoiceNumber} is already paid.");
        if (invoice.Status != BillingInvoiceStatus.Open) return (false, $"Invoice {invoice.InvoiceNumber} is {invoice.Status}; payment not applied.");
        PaymentInvoiceSnapshot? snapshot = paymentEvent.Invoice;
        invoice.RecordProviderAmounts(snapshot?.Charged?.Amount, snapshot?.Charged?.Currency, snapshot?.Settled?.Amount, snapshot?.Settled?.Currency);
        string notes = await PaymentSettlement.InvoicePaidAsync(db, invoice, snapshot?.PaidAt ?? paymentEvent.OccurredAt, now, ct);
        string difference = PaymentSettlement.ChargedDifference(invoice);
        if (difference.Length > 0)
            logger.LogWarning("Invoice {InvoiceNumber}: {Difference}.", invoice.InvoiceNumber, difference);
        return (true, notes + (difference.Length > 0 ? "; " + difference : "") + ".");
    }

    private async Task<(bool, string)> PaymentRequestUpdatedAsync(PaymentProviderEvent paymentEvent, string provider, DateTimeOffset now, CancellationToken ct)
    {
        PaymentRequestSnapshot? snapshot = paymentEvent.PaymentRequest;
        if (snapshot is null) return (false, "The event carries no payment request.");
        var request = await db.PaymentRequests.SingleOrDefaultAsync(x => x.Provider == provider && x.ProviderReference == snapshot.Reference, ct);
        if (request is null) return (false, $"No local payment request has the reference {snapshot.Reference}.");
        (bool applied, string detail) = await PaymentSettlement.ApplyRequestAsync(db, request, snapshot, now, ct);
        if (applied && request.ChargedAmount is { } charged && (charged != request.Amount || request.ChargedCurrency != request.Currency))
            logger.LogWarning("Payment request {Reference} charged {Charged} {ChargedCurrency} for {Amount} {Currency}.", request.ProviderReference,
                charged, request.ChargedCurrency, request.Amount, request.Currency);
        return (applied, detail);
    }

    private async Task<(bool, string)> PaymentFailedAsync(PaymentProviderEvent paymentEvent, string provider, DateTimeOffset now, CancellationToken ct)
    {
        (BillingInvoice? invoice, _) = await EnsureInvoiceAsync(paymentEvent, provider, ct);
        if (invoice is null) return (false, "No billing account matches the invoice customer.");
        if (invoice.Status != BillingInvoiceStatus.Open) return (false, $"Invoice {invoice.InvoiceNumber} is {invoice.Status}; the failure is not chased.");

        DunningCase? open = (await OpenCasesAsync(x => x.InvoiceId == invoice.Id, ct)).SingleOrDefault();
        if (open is not null)
        {
            open.RecordFailedAttempt();
            db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), open.Id, DunningStepKind.PaymentRetryFailed, now,
                $"Payment attempt {open.FailedAttempts} failed for invoice {invoice.InvoiceNumber}."));
            return (true, $"Recorded failed attempt {open.FailedAttempts} on the open dunning case.");
        }

        DunningOptions options = providers.Options.Dunning;
        var dunningCase = new DunningCase(Guid.NewGuid(), invoice.Id, invoice.SubscriptionId, invoice.BillingAccountId, now,
            options.ReminderOffsets.ToArray(), options.GracePeriod);
        db.DunningCases.Add(dunningCase);
        db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunningCase.Id, DunningStepKind.Opened, now,
            $"Payment failed for invoice {invoice.InvoiceNumber}; grace period ends {dunningCase.GraceEndsAt.ToString("O", CultureInfo.InvariantCulture)}."));
        string detail = $"Opened dunning case {dunningCase.Id}";
        if (invoice.SubscriptionId is { } subscriptionId)
        {
            TenantSubscription? subscription = await db.TenantSubscriptions.SingleOrDefaultAsync(x => x.Id == subscriptionId, ct);
            if (subscription?.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing)
            {
                subscription.MarkPastDue($"Payment failed for invoice {invoice.InvoiceNumber}.");
                detail += "; subscription past due";
            }
        }
        return (true, detail + ".");
    }

    private (bool, string) DisputeOpened(PaymentProviderEvent paymentEvent)
    {
        PaymentDisputeSnapshot? dispute = paymentEvent.Dispute;
        if (dispute is null) return (false, "The event carries no dispute.");
        logger.LogWarning("Payment dispute {DisputeReference} opened for {Amount} {Currency}: {Reason}", dispute.Reference, dispute.Amount, dispute.Currency, dispute.Reason);
        return (true, $"Dispute {dispute.Reference} opened for {dispute.Amount.ToString(CultureInfo.InvariantCulture)} {dispute.Currency}: {dispute.Reason}.");
    }

    private async Task<(BillingInvoice? Invoice, bool Created)> EnsureInvoiceAsync(PaymentProviderEvent paymentEvent, string provider, CancellationToken ct)
    {
        PaymentInvoiceSnapshot? snapshot = paymentEvent.Invoice;
        if (snapshot is null) return (null, false);
        BillingInvoice? existing = await db.BillingInvoices.SingleOrDefaultAsync(x => x.ProviderInvoiceReference == snapshot.Reference, ct);
        if (existing is not null) return (existing, false);

        string? customer = snapshot.CustomerReference ?? paymentEvent.CustomerReference;
        var account = customer is null ? null : await db.BillingAccounts.SingleOrDefaultAsync(x => x.Provider == provider
            && x.ProviderCustomerReference == customer && x.Status != BillingAccountStatus.Closed, ct);
        if (account is null) return (null, false);
        Guid? subscriptionId = snapshot.SubscriptionReference is null ? null : await db.TenantSubscriptions
            .Where(x => x.ProviderSubscriptionReference == snapshot.SubscriptionReference).Select(x => (Guid?)x.Id).SingleOrDefaultAsync(ct);

        // The local record keeps total = subtotal + tax, so discounts are folded into the subtotal.
        decimal total = Math.Max(0, snapshot.Total);
        decimal tax = Math.Clamp(snapshot.Tax, 0, total);
        DateTimeOffset dueAt = snapshot.DueAt is { } due && due >= snapshot.IssuedAt ? due : snapshot.IssuedAt;
        var invoice = new BillingInvoice(Guid.NewGuid(), account.Id, subscriptionId, snapshot.Number ?? snapshot.Reference, snapshot.Reference,
            total - tax, tax, total, snapshot.Currency, snapshot.IssuedAt, dueAt);
        db.BillingInvoices.Add(invoice);
        return (invoice, true);
    }

    private async Task<DunningCase[]> OpenCasesAsync(System.Linq.Expressions.Expression<Func<DunningCase, bool>> filter, CancellationToken ct)
        => await db.DunningCases.Where(x => x.Status == DunningCaseStatus.Open).Where(filter).ToArrayAsync(ct);

    private async Task<string> CloseDunningAsync(Guid subscriptionId, DateTimeOffset now, string reason, CancellationToken ct)
    {
        DunningCase[] cases = await OpenCasesAsync(x => x.SubscriptionId == subscriptionId, ct);
        foreach (DunningCase dunning in cases)
        {
            dunning.Close(now, reason);
            db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.Closed, now, reason));
        }
        return cases.Length == 0 ? "" : $"closed {cases.Length} dunning case(s)";
    }
}
