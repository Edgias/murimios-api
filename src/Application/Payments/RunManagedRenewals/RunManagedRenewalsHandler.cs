using System.Globalization;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.Payments.RunManagedRenewals;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using DunningStep = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStep;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using PaymentRequestPurpose = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestPurpose;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;

public sealed record RunManagedRenewalsCommand : IRequest<RunManagedRenewalsResult>;

public sealed record RunManagedRenewalsResult(int Invoiced, int Requested, int Cancelled);

/// <summary>
/// Renews the current tenant's subscriptions at providers that cannot charge automatically (task 28). At period
/// end it advances the period, issues a MurimiOS invoice, opens a dunning case so the task 18 reminders, grace
/// period and suspension apply unchanged, marks the subscription past due (access continues during grace) and
/// issues the first payment request. Payment resolves the case and reactivates the subscription. Card providers
/// renew themselves and are not touched here.
/// </summary>
public sealed class RunManagedRenewalsHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, TimeProvider time, ILogger<RunManagedRenewalsHandler> logger) : IRequestHandler<RunManagedRenewalsCommand, RunManagedRenewalsResult>
{
    public async Task<RunManagedRenewalsResult> Handle(RunManagedRenewalsCommand message, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        int invoiced = 0, requested = 0, cancelled = 0;
        using IDisposable control = routing.EnterControlPlane();
        TenantSubscription[] due = await db.TenantSubscriptions.Where(x => x.ManagedRenewalProvider != null && x.CurrentPeriodEndsAt <= now
            && (x.Status == SubscriptionStatus.Active || x.Status == SubscriptionStatus.Trialing || x.Status == SubscriptionStatus.PastDue))
            .OrderBy(x => x.CurrentPeriodEndsAt).ToArrayAsync(cancellationToken);
        DunningOptions dunningOptions = providers.Options.Dunning;
        foreach (TenantSubscription subscription in due)
        {
            DateTimeOffset periodStart = subscription.CurrentPeriodEndsAt;
            if (subscription.CancelAt is { } cancelAt && cancelAt <= periodStart)
            {
                subscription.Cancel(cancelAt, "Scheduled cancellation reached.");
                cancelled++;
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }
            string providerName = subscription.ManagedRenewalProvider!;
            BillingAccount? account = await db.BillingAccounts.SingleOrDefaultAsync(x => x.Status != BillingAccountStatus.Closed && x.Provider == providerName, cancellationToken);
            if (account is null)
            {
                logger.LogWarning("Subscription {SubscriptionId} of tenant {TenantId} is renewed at {Provider} but has no open billing account there; an operator must invoice it.",
                    subscription.Id, tenant.TenantId, providerName);
                continue;
            }
            var plan = await db.SaasPlanVersions.AsNoTracking().SingleAsync(x => x.Id == subscription.PlanVersionId, cancellationToken);

            DateTimeOffset periodEnd = ManagedBilling.NextPeriodEnd(periodStart, plan.BillingInterval);
            BillingInvoice invoice = ManagedBilling.CreateInvoice(db, account, subscription.Id, plan.BasePrice, plan.Currency, now, periodStart);
            subscription.Renew(periodStart, periodEnd);
            if (subscription.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing)
                subscription.MarkPastDue($"Awaiting payment of renewal invoice {invoice.InvoiceNumber}.");
            var dunning = new DunningCase(Guid.NewGuid(), invoice.Id, subscription.Id, account.Id, now, dunningOptions.ReminderOffsets.ToArray(), dunningOptions.GracePeriod);
            db.DunningCases.Add(dunning);
            db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.Opened, now,
                $"Renewal invoice {invoice.InvoiceNumber} issued for the period to {periodEnd.ToString("O", CultureInfo.InvariantCulture)}; grace period ends {dunning.GraceEndsAt.ToString("O", CultureInfo.InvariantCulture)}."));
            invoiced++;

            IPaymentProvider? provider = providers.Find(providerName);
            if (provider?.Capabilities.PaymentRequests == true)
            {
                try
                {
                    await ManagedBilling.IssueRequestAsync(db, provider, tenant.TenantId, account, invoice, PaymentRequestPurpose.Renewal, subscription.Id, null, now, cancellationToken);
                    requested++;
                }
                catch (PaymentProviderException exception)
                {
                    // The invoice and dunning case stand; the dunning reminders issue the request again.
                    logger.LogWarning("Payment provider {Provider} refused the renewal request for invoice {InvoiceNumber}: {Reason}", providerName, invoice.InvoiceNumber, exception.Message);
                }
            }
            else
            {
                logger.LogWarning("Payment provider {Provider} for subscription {SubscriptionId} is not registered or takes no payment requests.", providerName, subscription.Id);
            }
            await db.SaveChangesAsync(cancellationToken);
        }
        if (invoiced + cancelled > 0)
            logger.LogInformation("Managed renewals for tenant {TenantId}: {Invoiced} invoiced, {Requested} payment request(s), {Cancelled} cancelled.",
                tenant.TenantId, invoiced, requested, cancelled);
        return new RunManagedRenewalsResult(invoiced, requested, cancelled);
    }
}
