using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Payments.StartCheckout;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;
using BillingInvoice = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoice;
using BillingInvoiceStatus = global::EdgIQ.MurimiOS.Domain.BillingInvoice.BillingInvoiceStatus;
using PaymentRequest = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequest;
using PaymentRequestPurpose = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestPurpose;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using SaasPlanStatus = global::EdgIQ.MurimiOS.Domain.SaasPlanVersion.SaasPlanStatus;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantAccountStatus = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccountStatus;
using TenantSubscription = global::EdgIQ.MurimiOS.Domain.TenantSubscription.TenantSubscription;

/// <param name="BillingEmail">Needed only the first time, when MurimiOS creates the provider customer.</param>
public sealed record StartCheckoutCommand(Guid PlanVersionId, string? BillingEmail) : IRequest<UseCaseResult>;

/// <summary>
/// Starts paying for a published plan version at the tenant's payment provider, chosen by routing (task 28).
/// A card provider gets a provider-hosted subscription checkout (task 18). A provider without automatic
/// charging gets a MurimiOS invoice and a payment request the payer approves out of band; the subscription
/// starts when it succeeds. For such a subscription with an unpaid invoice, checkout issues a new request for
/// that invoice. A country with no provider gets 409 <c>no_payment_provider_for_country</c>: a platform
/// operator invoices that tenant and records payments by hand. Card details never reach MurimiOS.
/// </summary>
public sealed class StartCheckoutHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, IOptions<NotificationLinkOptions> links, TimeProvider time, ILogger<StartCheckoutHandler> logger)
    : IRequestHandler<StartCheckoutCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(StartCheckoutCommand message, CancellationToken cancellationToken)
    {
        if (!providers.Any) return Conflict("payments_not_configured", "No payment provider is configured.");
        DateTimeOffset now = time.GetUtcNow();

        using IDisposable control = routing.EnterControlPlane();
        var account = await db.TenantAccounts.SingleOrDefaultAsync(cancellationToken);
        if (account is null) return UseCaseResults.NotFound(new { code = "tenant_account_required", message = "Provision the tenant account first." });
        if (account.Status == TenantAccountStatus.Closed) return Conflict("tenant_closed", "A closed tenant cannot subscribe.");

        var plan = await db.SaasPlanVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.PlanVersionId, cancellationToken);
        if (plan is null) return UseCaseResults.NotFound(new { code = "plan_not_found", message = "The plan version does not exist." });
        if (plan.Status != SaasPlanStatus.Published || plan.EffectiveFrom > now || plan.EffectiveTo <= now)
            return Conflict("plan_not_available", "Only a published plan version that is in effect can be bought.");

        PaymentRouteDecision decision = await PaymentRouting.ForTenantAsync(db, providers, account.CountryCode, account.BillingCurrency, now, cancellationToken);
        if (decision.Provider is null)
            return Conflict("no_payment_provider_for_country",
                $"No payment provider serves {account.CountryCode} ({account.BillingCurrency}). A platform operator invoices this tenant and records payments.");
        IPaymentProvider? provider = providers.Find(decision.Provider);
        if (provider is null)
            return Conflict("payment_provider_not_registered", $"The tenant's payment provider '{decision.Provider}' is not available in this deployment.");
        PaymentProviderCapabilities capabilities = provider.Capabilities;
        if (!links.Value.IsConfigured) return Conflict("notification_links_not_configured", "Checkout needs Notifications:Links:BaseUrl to be configured.");
        if (!capabilities.CoversCurrency(plan.Currency))
            return Conflict("plan_currency_not_supported", $"Payment provider '{provider.Name}' does not take {plan.Currency}.");

        TenantSubscription? current = await db.TenantSubscriptions.FirstOrDefaultAsync(x => (x.ProviderSubscriptionReference != null || x.ManagedRenewalProvider != null)
            && (x.Status == SubscriptionStatus.Trialing || x.Status == SubscriptionStatus.Active
                || x.Status == SubscriptionStatus.PastDue || x.Status == SubscriptionStatus.Suspended), cancellationToken);
        BillingInvoice? unpaid = current?.ManagedRenewalProvider is not null && current.ManagedRenewalProvider == provider.Name
            ? await db.BillingInvoices.Where(x => x.SubscriptionId == current.Id && x.Status == BillingInvoiceStatus.Open)
                .OrderBy(x => x.IssuedAt).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (current is not null && unpaid is null)
            return Conflict("subscription_exists", "The tenant already has a paid subscription. Use the billing portal to change or cancel it.");

        PaymentRequest? pending = await db.PaymentRequests.AsNoTracking().Where(x => x.Status == PaymentRequestStatus.Pending && x.ExpiresAt > now
            && (unpaid == null ? x.Purpose == PaymentRequestPurpose.InitialSubscription && x.PlanVersionId == plan.Id : x.InvoiceId == unpaid.Id))
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (pending is not null) return Requested(pending);

        BillingAccount? billing = await db.BillingAccounts.SingleOrDefaultAsync(x => x.Status != BillingAccountStatus.Closed, cancellationToken);
        if (billing is not null && billing.Provider != provider.Name)
        {
            // The tenant moved provider. The old account closes only once nothing is in flight there.
            if (await db.PaymentRequests.AnyAsync(x => x.Provider == billing.Provider && x.Status == PaymentRequestStatus.Pending, cancellationToken))
                return Conflict("payment_request_pending", $"A payment at '{billing.Provider}' is still pending. Try again once it finishes or expires.");
            billing.Close();
            billing = null;
        }
        if (billing?.Status == BillingAccountStatus.Suspended) return Conflict("billing_account_suspended", "The billing account is suspended.");

        try
        {
            if (billing is null)
            {
                if (string.IsNullOrWhiteSpace(message.BillingEmail) || !message.BillingEmail.Contains('@'))
                    return UseCaseResults.BadRequest(new { code = "billing_email_required", message = "A billing email address is required for the first checkout." });
                string customer = await provider.UpsertCustomerAsync(
                    new PaymentCustomer(tenant.TenantId, message.BillingEmail.Trim(), account.LegalName, account.CountryCode), cancellationToken);
                billing = new BillingAccount(Guid.NewGuid(), provider.Name, customer, message.BillingEmail, null, now);
                db.BillingAccounts.Add(billing);
            }
            await db.SaveChangesAsync(cancellationToken);

            if (capabilities.AutomaticRecurring && capabilities.HostedCheckout)
            {
                PaymentOptions options = providers.Options;
                PaymentRedirect redirect = await provider.StartCheckoutAsync(new PaymentCheckoutRequest(
                    tenant.TenantId,
                    billing.ProviderCustomerReference,
                    new PaymentPlanPrice(plan.Id, plan.Code, plan.PlanVersion, plan.BillingInterval, plan.BasePrice, plan.Currency),
                    new Uri(links.Value.Build(options.CheckoutSuccessPath)),
                    new Uri(links.Value.Build(options.CheckoutCancelPath)),
                    $"checkout-{tenant.TenantId:N}-{plan.Id:N}-{now:yyyyMMddHHmm}"), cancellationToken);
                return UseCaseResults.Ok(new { provider = provider.Name, sessionReference = redirect.SessionReference, url = redirect.Url, expiresAt = redirect.ExpiresAt });
            }

            BillingInvoice invoice = unpaid ?? ManagedBilling.CreateInvoice(db, billing, null, plan.BasePrice, plan.Currency, now, now);
            PaymentRequest request = unpaid is null
                ? await ManagedBilling.IssueRequestAsync(db, provider, tenant.TenantId, billing, invoice, PaymentRequestPurpose.InitialSubscription, null, plan.Id, now, cancellationToken)
                : await ManagedBilling.IssueRequestAsync(db, provider, tenant.TenantId, billing, invoice, PaymentRequestPurpose.Renewal, current!.Id, null, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return Requested(request);
        }
        catch (PaymentProviderException exception)
        {
            logger.LogWarning("Payment provider {Provider} refused checkout for tenant {TenantId}: {Reason}", provider.Name, tenant.TenantId, exception.Message);
            return UseCaseResults.Json(new { code = "payment_provider_unavailable", message = "The payment provider could not start checkout. Try again later." }, statusCode: 502);
        }
    }

    /// <summary>The same shape as a hosted checkout, plus the request id; <c>url</c> is null when the payer approves on their phone only.</summary>
    private static UseCaseResult Requested(PaymentRequest request) => UseCaseResults.Ok(new
    {
        provider = request.Provider,
        sessionReference = request.ProviderReference,
        url = request.ApprovalUrl,
        expiresAt = request.ExpiresAt,
        paymentRequestId = request.Id,
        invoiceId = request.InvoiceId
    });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
