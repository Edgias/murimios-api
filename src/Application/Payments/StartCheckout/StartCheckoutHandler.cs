using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Payments.StartCheckout;
using BillingAccount = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccount;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;
using SaasPlanStatus = global::EdgIQ.MurimiOS.Domain.SaasPlanVersion.SaasPlanStatus;
using SubscriptionStatus = global::EdgIQ.MurimiOS.Domain.TenantSubscription.SubscriptionStatus;
using TenantAccountStatus = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccountStatus;

/// <param name="BillingEmail">Needed only the first time, when MurimiOS creates the provider customer.</param>
public sealed record StartCheckoutCommand(Guid PlanVersionId, string? BillingEmail) : IRequest<UseCaseResult>;

/// <summary>
/// Starts a provider-hosted checkout for a published plan version. Creates the provider customer and the
/// local billing account on first use. Card details are entered on the provider's page only.
/// </summary>
public sealed class StartCheckoutHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, IOptions<NotificationLinkOptions> links, TimeProvider time, ILogger<StartCheckoutHandler> logger)
    : IRequestHandler<StartCheckoutCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(StartCheckoutCommand message, CancellationToken cancellationToken)
    {
        IPaymentProvider? provider = providers.Active;
        if (provider is null) return Conflict("payments_not_configured", "No payment provider is configured.");
        if (!links.Value.IsConfigured) return Conflict("notification_links_not_configured", "Checkout needs Notifications:Links:BaseUrl to be configured.");
        DateTimeOffset now = time.GetUtcNow();

        using IDisposable control = routing.EnterControlPlane();
        var account = await db.TenantAccounts.SingleOrDefaultAsync(cancellationToken);
        if (account is null) return UseCaseResults.NotFound(new { code = "tenant_account_required", message = "Provision the tenant account first." });
        if (account.Status == TenantAccountStatus.Closed) return Conflict("tenant_closed", "A closed tenant cannot subscribe.");

        var plan = await db.SaasPlanVersions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == message.PlanVersionId, cancellationToken);
        if (plan is null) return UseCaseResults.NotFound(new { code = "plan_not_found", message = "The plan version does not exist." });
        if (plan.Status != SaasPlanStatus.Published || plan.EffectiveFrom > now || plan.EffectiveTo <= now)
            return Conflict("plan_not_available", "Only a published plan version that is in effect can be bought.");

        if (await db.TenantSubscriptions.AnyAsync(x => x.ProviderSubscriptionReference != null
            && (x.Status == SubscriptionStatus.Trialing || x.Status == SubscriptionStatus.Active
                || x.Status == SubscriptionStatus.PastDue || x.Status == SubscriptionStatus.Suspended), cancellationToken))
            return Conflict("subscription_exists", "The tenant already has a paid subscription. Use the billing portal to change or cancel it.");

        BillingAccount? billing = await db.BillingAccounts.SingleOrDefaultAsync(x => x.Status != BillingAccountStatus.Closed, cancellationToken);
        if (billing is not null && billing.Provider != provider.Name)
            return Conflict("billing_account_other_provider", "The tenant's billing account belongs to another payment provider.");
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
                await db.SaveChangesAsync(cancellationToken);
            }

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
        catch (PaymentProviderException exception)
        {
            logger.LogWarning("Payment provider {Provider} refused checkout for tenant {TenantId}: {Reason}", provider.Name, tenant.TenantId, exception.Message);
            return UseCaseResults.Json(new { code = "payment_provider_unavailable", message = "The payment provider could not start checkout. Try again later." }, statusCode: 502);
        }
    }

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
