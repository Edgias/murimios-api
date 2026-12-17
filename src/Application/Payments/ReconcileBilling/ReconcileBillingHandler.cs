using System.Globalization;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.Payments.ReconcileBilling;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;
using BillingDiscrepancy = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingDiscrepancy;
using BillingDiscrepancyKind = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingDiscrepancyKind;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using BillingReconciliationRun = global::EdgIQ.MurimiOS.Domain.BillingReconciliationRun.BillingReconciliationRun;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;

/// <param name="Provider">The provider to reconcile; the platform default when null.</param>
public sealed record ReconcileBillingCommand(DateOnly RunDate, string? Provider = null) : IRequest<ReconcileBillingResult>;

public sealed record ReconcileBillingResult(bool Ran, Guid? RunId, int Discrepancies, string? Error = null);

/// <summary>
/// Compares the provider's subscriptions and invoices for the current tenant with the local records and
/// stores every difference as a <see cref="BillingDiscrepancy"/>. It never changes subscriptions or
/// invoices: an operator decides what is right. One run per tenant, provider and day.
/// </summary>
public sealed class ReconcileBillingHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, TimeProvider time, ILogger<ReconcileBillingHandler> logger) : IRequestHandler<ReconcileBillingCommand, ReconcileBillingResult>
{
    private static readonly TimeSpan PeriodTolerance = TimeSpan.FromMinutes(1);

    public async Task<ReconcileBillingResult> Handle(ReconcileBillingCommand message, CancellationToken cancellationToken)
    {
        IPaymentProvider? provider = message.Provider is null ? providers.Default : providers.Find(message.Provider);
        // Providers without automatic recurring charges have no provider-side subscriptions; their requests are polled instead.
        if (provider is null || !provider.Capabilities.AutomaticRecurring) return new(false, null, 0);
        using IDisposable control = routing.EnterControlPlane();
        if (await db.BillingReconciliationRuns.AnyAsync(x => x.Provider == provider.Name && x.RunDate == message.RunDate, cancellationToken))
            return new(false, null, 0);

        var run = new BillingReconciliationRun(Guid.NewGuid(), provider.Name, message.RunDate, time.GetUtcNow());
        db.BillingReconciliationRuns.Add(run);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another worker claimed this tenant and day.
            return new(false, null, 0);
        }

        var found = new List<BillingDiscrepancy>();
        int subscriptionsChecked = 0, invoicesChecked = 0;
        try
        {
            string[] customers = await db.BillingAccounts.AsNoTracking()
                .Where(x => x.Provider == provider.Name && x.Status != BillingAccountStatus.Closed)
                .Select(x => x.ProviderCustomerReference).ToArrayAsync(cancellationToken);
            var atProvider = new Dictionary<string, PaymentSubscriptionSnapshot>(StringComparer.Ordinal);
            foreach (string customer in customers)
                foreach (PaymentSubscriptionSnapshot snapshot in await provider.ListSubscriptionsAsync(customer, cancellationToken))
                    atProvider[snapshot.Reference] = snapshot;

            var local = await db.TenantSubscriptions.AsNoTracking().Where(x => x.ProviderSubscriptionReference != null).ToArrayAsync(cancellationToken);
            var localReferences = local.Select(x => x.ProviderSubscriptionReference!).ToHashSet(StringComparer.Ordinal);
            foreach (PaymentSubscriptionSnapshot snapshot in atProvider.Values.Where(x => !localReferences.Contains(x.Reference)
                && x.State is not (PaymentSubscriptionState.Cancelled or PaymentSubscriptionState.Incomplete)))
                found.Add(Discrepancy(run, BillingDiscrepancyKind.SubscriptionMissingLocally, null, snapshot.Reference, null, snapshot.State.ToString()));

            foreach (var subscription in local.Where(x => x.Status is not (SubscriptionStatus.Cancelled or SubscriptionStatus.Expired)))
            {
                subscriptionsChecked++;
                string reference = subscription.ProviderSubscriptionReference!;
                PaymentSubscriptionSnapshot? snapshot = atProvider.GetValueOrDefault(reference)
                    ?? await provider.GetSubscriptionAsync(reference, cancellationToken);
                if (snapshot is null)
                {
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.SubscriptionMissingAtProvider, subscription.Id, reference, subscription.Status.ToString(), null));
                    continue;
                }
                if (!Matches(subscription.Status, snapshot.State))
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.SubscriptionStatusMismatch, subscription.Id, reference, subscription.Status.ToString(), snapshot.State.ToString()));
                if ((subscription.CurrentPeriodEndsAt - snapshot.CurrentPeriodEndsAt).Duration() > PeriodTolerance)
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.SubscriptionPeriodMismatch, subscription.Id, reference,
                        subscription.CurrentPeriodEndsAt.ToString("O", CultureInfo.InvariantCulture), snapshot.CurrentPeriodEndsAt.ToString("O", CultureInfo.InvariantCulture)));
            }

            var openInvoices = await db.BillingInvoices.AsNoTracking()
                .Where(x => x.ProviderInvoiceReference != null && x.Status == BillingInvoiceStatus.Open).ToArrayAsync(cancellationToken);
            foreach (var invoice in openInvoices)
            {
                invoicesChecked++;
                PaymentInvoiceSnapshot? snapshot = await provider.GetInvoiceAsync(invoice.ProviderInvoiceReference!, cancellationToken);
                if (snapshot is null)
                {
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.InvoiceMissingAtProvider, invoice.Id, invoice.ProviderInvoiceReference, invoice.Status.ToString(), null));
                    continue;
                }
                if (snapshot.State != PaymentInvoiceState.Open)
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.InvoiceStatusMismatch, invoice.Id, snapshot.Reference, invoice.Status.ToString(), snapshot.State.ToString()));
                if (snapshot.Total != invoice.Total || !string.Equals(snapshot.Currency, invoice.Currency, StringComparison.OrdinalIgnoreCase))
                    found.Add(Discrepancy(run, BillingDiscrepancyKind.InvoiceTotalMismatch, invoice.Id, snapshot.Reference,
                        $"{invoice.Total.ToString(CultureInfo.InvariantCulture)} {invoice.Currency}", $"{snapshot.Total.ToString(CultureInfo.InvariantCulture)} {snapshot.Currency}"));
            }

            db.BillingDiscrepancies.AddRange(found);
            run.Complete(time.GetUtcNow(), subscriptionsChecked, invoicesChecked, found.Count);
        }
        catch (PaymentProviderException exception)
        {
            logger.LogWarning("Billing reconciliation for tenant {TenantId} failed at {Provider}: {Reason}", tenant.TenantId, provider.Name, exception.Message);
            found.Clear();
            run.Fail(time.GetUtcNow(), exception.Message);
        }
        await db.SaveChangesAsync(cancellationToken);
        if (found.Count > 0)
            logger.LogWarning("Billing reconciliation for tenant {TenantId} found {Count} discrepancy(ies) in run {RunId}.", tenant.TenantId, found.Count, run.Id);
        return new(true, run.Id, found.Count, run.Error);
    }

    /// <summary>Local states that are consistent with the provider state.</summary>
    private static bool Matches(SubscriptionStatus local, PaymentSubscriptionState provider) => provider switch
    {
        PaymentSubscriptionState.Active => local == SubscriptionStatus.Active,
        PaymentSubscriptionState.Trialing => local == SubscriptionStatus.Trialing,
        // Local dunning may already have suspended while the provider is still retrying.
        PaymentSubscriptionState.PastDue or PaymentSubscriptionState.Unpaid => local is SubscriptionStatus.PastDue or SubscriptionStatus.Suspended,
        PaymentSubscriptionState.Paused => local == SubscriptionStatus.Suspended,
        PaymentSubscriptionState.Cancelled => local is SubscriptionStatus.Cancelled or SubscriptionStatus.Expired,
        _ => false
    };

    private BillingDiscrepancy Discrepancy(BillingReconciliationRun run, BillingDiscrepancyKind kind, Guid? localId, string? reference, string? localValue, string? providerValue)
        => new(Guid.NewGuid(), run.Id, kind, localId, reference, localValue, providerValue, time.GetUtcNow());
}
