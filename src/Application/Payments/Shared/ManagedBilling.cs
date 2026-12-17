using System.Globalization;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Payments.Shared;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using PaymentRequest = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequest;
using PaymentRequestPurpose = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestPurpose;

/// <summary>
/// Billing that MurimiOS drives itself for providers without automatic recurring charges (task 28): it issues
/// its own invoices and asks the provider for one payment request per attempt.
/// </summary>
public static class ManagedBilling
{
    /// <summary>A new open invoice with a MurimiOS number; no tax is calculated (none is configured for these providers).</summary>
    public static BillingInvoice CreateInvoice(IPlatformDbContext db, BillingAccount account, Guid? subscriptionId, decimal amount, string currency,
        DateTimeOffset issuedAt, DateTimeOffset dueAt)
    {
        string number = $"MOS-{issuedAt.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
        var invoice = new BillingInvoice(Guid.NewGuid(), account.Id, subscriptionId, number, null, amount, 0m, amount, currency, issuedAt,
            dueAt < issuedAt ? issuedAt : dueAt);
        db.BillingInvoices.Add(invoice);
        return invoice;
    }

    /// <summary>
    /// Asks the provider for a payment request for the invoice and adds the local record (the caller saves).
    /// The idempotency key is the invoice and attempt number, so a retried call after a lost response returns
    /// the same request at the provider.
    /// </summary>
    public static async Task<PaymentRequest> IssueRequestAsync(IPlatformDbContext db, IPaymentProvider provider, Guid tenantId, BillingAccount account,
        BillingInvoice invoice, PaymentRequestPurpose purpose, Guid? subscriptionId, Guid? planVersionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!provider.Capabilities.PaymentRequests)
            throw new PaymentProviderException($"Payment provider '{provider.Name}' does not take payment requests.");
        int attempt = await db.PaymentRequests.CountAsync(x => x.InvoiceId == invoice.Id, cancellationToken) + 1;
        PaymentRequestSnapshot snapshot = await provider.CreatePaymentRequestAsync(new PaymentRequestCreate(tenantId, account.ProviderCustomerReference,
            invoice.InvoiceNumber, invoice.Total, invoice.Currency, $"MurimiOS invoice {invoice.InvoiceNumber}", null,
            $"payreq-{invoice.Id:N}-{attempt.ToString(CultureInfo.InvariantCulture)}"), cancellationToken);
        if (snapshot.State != PaymentRequestState.Pending)
            throw new PaymentProviderException($"Payment provider '{provider.Name}' returned a request that is not pending.");
        DateTimeOffset expiresAt = snapshot.ExpiresAt > now ? snapshot.ExpiresAt : now.AddMinutes(1);
        DateTimeOffset? nextPoll = provider.Capabilities.StatusPollInterval is { } interval ? now + interval : null;
        var request = new PaymentRequest(Guid.NewGuid(), provider.Name, invoice.Id, subscriptionId, planVersionId, purpose, snapshot.Reference,
            invoice.Total, invoice.Currency, now, expiresAt, snapshot.ApprovalUrl?.ToString(), nextPoll);
        db.PaymentRequests.Add(request);
        return request;
    }

    public static DateTimeOffset NextPeriodEnd(DateTimeOffset start, BillingInterval interval)
        => interval == BillingInterval.Annual ? start.AddYears(1) : start.AddMonths(1);
}
