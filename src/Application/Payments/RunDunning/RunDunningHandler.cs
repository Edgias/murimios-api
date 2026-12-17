using System.Globalization;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Payments.RunDunning;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using DunningAction = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningAction;
using DunningCase = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCase;
using DunningCaseStatus = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningCaseStatus;
using DunningStep = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStep;
using DunningStepKind = global::EdgIQ.MurimiOS.Domain.DunningCase.DunningStepKind;
using NotificationDelivery = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDelivery;
using PaymentRequestPurpose = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestPurpose;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;

public sealed record RunDunningCommand : IRequest<RunDunningResult>;

public sealed record RunDunningResult(int RemindersSent, int Suspended);

/// <summary>
/// Advances the current tenant's open dunning cases: queues each due reminder email (task 14 delivery) and,
/// once the grace period has ended, suspends the subscription through its existing lifecycle, which the
/// tenant lifecycle middleware then enforces. Every step is recorded on the case. For a subscription MurimiOS
/// renews itself (a provider without automatic charging, task 28) each reminder also issues a new payment
/// request when none is pending, so the payer gets a fresh prompt with each reminder.
/// </summary>
public sealed class RunDunningHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    INotificationPayloadProtector protector, IOptions<NotificationLinkOptions> links, PaymentProviders providers, TimeProvider time,
    ILogger<RunDunningHandler> logger) : IRequestHandler<RunDunningCommand, RunDunningResult>
{
    public async Task<RunDunningResult> Handle(RunDunningCommand message, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        int reminders = 0, suspended = 0;
        using IDisposable control = routing.EnterControlPlane();
        DunningCase[] due = await db.DunningCases.Where(x => x.Status == DunningCaseStatus.Open && x.NextActionAt <= now)
            .OrderBy(x => x.NextActionAt).ToArrayAsync(cancellationToken);
        foreach (DunningCase dunning in due)
        {
            DunningAction action = dunning.NextDue(now);
            if (action == DunningAction.None) continue;
            BillingAccount account = await db.BillingAccounts.SingleAsync(x => x.Id == dunning.BillingAccountId, cancellationToken);
            BillingInvoice invoice = await db.BillingInvoices.SingleAsync(x => x.Id == dunning.InvoiceId, cancellationToken);
            if (action == DunningAction.SendReminder)
            {
                NotificationDelivery delivery = Email(PaymentNotifications.ReminderTemplate, account, invoice, dunning, now);
                dunning.RecordReminder(now);
                db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.ReminderSent, now,
                    $"Reminder {dunning.RemindersSent} of {dunning.ReminderOffsetHours.Length} queued for invoice {invoice.InvoiceNumber}.", delivery.Id));
                reminders++;
                await RequestPaymentAsync(account, invoice, dunning, now, cancellationToken);
            }
            else
            {
                string detail = $"Grace period ended with invoice {invoice.InvoiceNumber} unpaid";
                if (dunning.SubscriptionId is { } subscriptionId)
                {
                    var subscription = await db.TenantSubscriptions.SingleOrDefaultAsync(x => x.Id == subscriptionId, cancellationToken);
                    if (subscription?.Status is SubscriptionStatus.Active or SubscriptionStatus.Trialing or SubscriptionStatus.PastDue)
                    {
                        subscription.Suspend($"Payment overdue: invoice {invoice.InvoiceNumber} unpaid after the grace period.");
                        detail += "; subscription suspended";
                    }
                }
                NotificationDelivery delivery = Email(PaymentNotifications.SuspendedTemplate, account, invoice, dunning, now);
                dunning.MarkSuspended(now);
                db.DunningSteps.Add(new DunningStep(Guid.NewGuid(), dunning.Id, DunningStepKind.Suspended, now, detail + ".", delivery.Id));
                suspended++;
            }
            await db.SaveChangesAsync(cancellationToken);
        }
        if (reminders + suspended > 0)
            logger.LogInformation("Dunning for tenant {TenantId}: {Reminders} reminder(s), {Suspended} suspension(s).", tenant.TenantId, reminders, suspended);
        return new RunDunningResult(reminders, suspended);
    }

    private async Task RequestPaymentAsync(BillingAccount account, BillingInvoice invoice, DunningCase dunning, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (dunning.SubscriptionId is not { } subscriptionId) return;
        var subscription = await db.TenantSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == subscriptionId, cancellationToken);
        IPaymentProvider? provider = providers.Find(subscription?.ManagedRenewalProvider);
        if (provider is null || !provider.Capabilities.PaymentRequests || account.Provider != provider.Name) return;
        if (await db.PaymentRequests.AnyAsync(x => x.InvoiceId == invoice.Id && x.Status == PaymentRequestStatus.Pending, cancellationToken)) return;
        try
        {
            await ManagedBilling.IssueRequestAsync(db, provider, tenant.TenantId, account, invoice, PaymentRequestPurpose.Renewal, subscriptionId, null, now, cancellationToken);
        }
        catch (PaymentProviderException exception)
        {
            // The reminder still goes out; the next reminder or a checkout issues the request.
            logger.LogWarning("Payment provider {Provider} refused a payment request for invoice {InvoiceNumber}: {Reason}", provider.Name, invoice.InvoiceNumber, exception.Message);
        }
    }

    private NotificationDelivery Email(string template, BillingAccount account, BillingInvoice invoice, DunningCase dunning, DateTimeOffset now)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["invoiceNumber"] = invoice.InvoiceNumber,
            ["amountDue"] = invoice.Total.ToString("0.00", CultureInfo.InvariantCulture),
            ["currency"] = invoice.Currency,
            ["graceEndsAt"] = dunning.GraceEndsAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture),
            ["billingUrl"] = links.Value.IsConfigured ? links.Value.Build(providers.Options.BillingPagePath) : ""
        };
        return NotificationDeliveryRequests.Enqueue(db, protector, tenant.TenantId, new NotificationDeliveryRequest(
            NotificationChannels.Email, PaymentNotifications.Category, template, account.BillingEmail, values, [],
            SubjectType: "BillingInvoice", SubjectId: invoice.Id), now);
    }
}
