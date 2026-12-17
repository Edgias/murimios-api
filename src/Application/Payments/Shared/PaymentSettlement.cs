using System.Globalization;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Payments.Shared;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using DunningCaseStatus = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCaseStatus;
using DunningStep = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStep;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using PaymentRequest = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequest;
using PaymentRequestPurpose = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestPurpose;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;

/// <summary>
/// What a successful or unsuccessful payment does to invoices, dunning and subscriptions, shared by provider
/// webhooks, payment request polling and the card flow from task 18. Changes are added to the change tracker;
/// the caller saves. Callers must be inside <see cref="TenantDatabaseRoutingScope.EnterControlPlane"/>.
/// </summary>
public static class PaymentSettlement
{
    /// <summary>Marks an open invoice paid, resolves its dunning and reactivates a past-due or suspended subscription without other debt.</summary>
    public static async Task<string> InvoicePaidAsync(IPlatformDbContext db, BillingInvoice invoice, DateTimeOffset paidAt, DateTimeOffset now, CancellationToken ct)
    {
        invoice.MarkPaid(paidAt);
        var notes = new List<string> { $"Invoice {invoice.InvoiceNumber} paid" };

        DunningCase[] cases = await db.DunningCases.Where(x => x.Status == DunningCaseStatus.Open && x.InvoiceId == invoice.Id).ToArrayAsync(ct);
        foreach (DunningCase dunning in cases)
        {
            dunning.Resolve(now);
            db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.Resolved, now, $"Invoice {invoice.InvoiceNumber} paid."));
        }
        if (cases.Length > 0) notes.Add("dunning resolved");

        if (invoice.SubscriptionId is { } subscriptionId)
        {
            TenantSubscription? subscription = await db.TenantSubscriptions.SingleOrDefaultAsync(x => x.Id == subscriptionId, ct);
            Guid[] resolved = cases.Select(x => x.Id).ToArray();
            bool otherDebt = await db.DunningCases.AnyAsync(x => x.SubscriptionId == subscriptionId && x.Status == DunningCaseStatus.Open && !resolved.Contains(x.Id), ct);
            if (subscription?.Status is SubscriptionStatus.PastDue or SubscriptionStatus.Suspended && !otherDebt)
            {
                subscription!.Activate(now);
                notes.Add("subscription reactivated");
            }
        }
        return string.Join("; ", notes);
    }

    /// <summary>A note when the provider charged something other than the invoice total; empty otherwise.</summary>
    public static string ChargedDifference(BillingInvoice invoice) => invoice.ChargedDiffers
        ? $"provider charged {invoice.ChargedAmount!.Value.ToString(CultureInfo.InvariantCulture)} {invoice.ChargedCurrency} against an invoice of {invoice.Total.ToString(CultureInfo.InvariantCulture)} {invoice.Currency}"
        : "";

    /// <summary>
    /// Applies a provider report about a payment request. The first terminal state wins: a request that has
    /// already finished ignores later reports (duplicate or late callbacks, a poll racing a callback). A pending
    /// report after the request's expiry expires it.
    /// </summary>
    public static async Task<(bool Applied, string Detail)> ApplyRequestAsync(IPlatformDbContext db, PaymentRequest request, PaymentRequestSnapshot snapshot,
        DateTimeOffset now, CancellationToken ct)
    {
        if (!request.IsPending) return (false, $"Payment request {request.ProviderReference} is already {request.Status}.");
        switch (snapshot.State)
        {
            case PaymentRequestState.Succeeded:
                return (true, await SucceededAsync(db, request, snapshot, now, ct));
            case PaymentRequestState.Failed:
                request.Fail(snapshot.CompletedAt ?? now, snapshot.FailureReason);
                return (true, await UnsuccessfulAsync(db, request, "declined", now, ct));
            case PaymentRequestState.Expired:
                request.Expire(snapshot.CompletedAt ?? now);
                return (true, await UnsuccessfulAsync(db, request, "expired", now, ct));
            default:
                if (now < request.ExpiresAt) return (false, $"Payment request {request.ProviderReference} is still pending.");
                request.Expire(now);
                return (true, await UnsuccessfulAsync(db, request, "expired", now, ct));
        }
    }

    private static async Task<string> SucceededAsync(IPlatformDbContext db, PaymentRequest request, PaymentRequestSnapshot snapshot, DateTimeOffset now, CancellationToken ct)
    {
        DateTimeOffset paidAt = snapshot.CompletedAt ?? now;
        PaymentMoney? charged = snapshot.Charged ?? new PaymentMoney(snapshot.Amount, snapshot.Currency);
        request.Succeed(paidAt, charged.Amount, charged.Currency, snapshot.Settled?.Amount, snapshot.Settled?.Currency);
        BillingInvoice invoice = await db.BillingInvoices.SingleAsync(x => x.Id == request.InvoiceId, ct);
        invoice.RecordProviderAmounts(request.ChargedAmount, request.ChargedCurrency, request.SettledAmount, request.SettledCurrency);
        var notes = new List<string> { $"Payment request {request.ProviderReference} succeeded" };
        if (invoice.Status != BillingInvoiceStatus.Open)
        {
            // Paid twice (for example an operator recorded it by hand) or voided: keep the money visible for an operator.
            notes.Add($"invoice {invoice.InvoiceNumber} was already {invoice.Status}, so the payment needs an operator");
        }
        else
        {
            notes.Add(await InvoicePaidAsync(db, invoice, paidAt, now, ct));
            if (request.Purpose == PaymentRequestPurpose.InitialSubscription && invoice.SubscriptionId is null)
                notes.Add(await StartSubscriptionAsync(db, request, invoice, paidAt, now, ct));
        }
        string difference = ChargedDifference(invoice);
        if (difference.Length > 0) notes.Add(difference);
        return string.Join("; ", notes) + ".";
    }

    private static async Task<string> StartSubscriptionAsync(IPlatformDbContext db, PaymentRequest request, BillingInvoice invoice, DateTimeOffset paidAt,
        DateTimeOffset now, CancellationToken ct)
    {
        var plan = await db.SaasPlanVersions.AsNoTracking().SingleAsync(x => x.Id == request.PlanVersionId, ct);
        TenantSubscription[] replaced = await db.TenantSubscriptions.Where(x => x.Status == SubscriptionStatus.Trialing
            || x.Status == SubscriptionStatus.Active || x.Status == SubscriptionStatus.PastDue || x.Status == SubscriptionStatus.Suspended).ToArrayAsync(ct);
        foreach (TenantSubscription previous in replaced) previous.Cancel(now, $"Replaced by the subscription paid with request {request.ProviderReference}.");
        var subscription = new TenantSubscription(Guid.NewGuid(), plan.Id, paidAt, ManagedBilling.NextPeriodEnd(paidAt, plan.BillingInterval), null, null, now,
            $"payments:{request.Provider}", managedRenewalProvider: request.Provider);
        db.TenantSubscriptions.Add(subscription);
        invoice.AttachSubscription(subscription.Id);
        return $"started subscription {subscription.Id} for plan version {plan.Id}" + (replaced.Length > 0 ? $", replacing {replaced.Length}" : "");
    }

    private static async Task<string> UnsuccessfulAsync(IPlatformDbContext db, PaymentRequest request, string outcome, DateTimeOffset now, CancellationToken ct)
    {
        string detail = $"Payment request {request.ProviderReference} {outcome}";
        DunningCase? dunning = await db.DunningCases.SingleOrDefaultAsync(x => x.Status == DunningCaseStatus.Open && x.InvoiceId == request.InvoiceId, ct);
        if (dunning is null) return detail + ".";
        dunning.RecordFailedAttempt();
        db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.PaymentRetryFailed, now,
            $"{detail}: {request.FailureReason}"));
        return $"{detail}; recorded on dunning case {dunning.Id}.";
    }
}
