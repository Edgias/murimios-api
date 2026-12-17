using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Payments.OpenPortal;
using BillingAccountStatus = global::EdgIQ.MurimiOS.Domain.BillingAccount.BillingAccountStatus;

public sealed record OpenPortalCommand : IRequest<UseCaseResult>;

/// <summary>Opens the hosted customer portal of the billing account's provider for payment methods, invoices and cancellation.</summary>
public sealed class OpenPortalHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing, PaymentProviders providers,
    IOptions<NotificationLinkOptions> links, ILogger<OpenPortalHandler> logger) : IRequestHandler<OpenPortalCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(OpenPortalCommand message, CancellationToken cancellationToken)
    {
        if (!providers.Any) return UseCaseResults.Conflict(new { code = "payments_not_configured", message = "No payment provider is configured." });
        if (!links.Value.IsConfigured) return UseCaseResults.Conflict(new { code = "notification_links_not_configured", message = "The portal needs Notifications:Links:BaseUrl to be configured." });

        (string Provider, string Customer)? billing;
        using (routing.EnterControlPlane())
        {
            billing = await db.BillingAccounts.AsNoTracking().Where(x => x.Status != BillingAccountStatus.Closed)
                .Select(x => new ValueTuple<string, string>(x.Provider, x.ProviderCustomerReference)).SingleOrDefaultAsync(cancellationToken);
        }
        if (billing is not { } found) return UseCaseResults.NotFound(new { code = "billing_account_required", message = "Start a checkout before opening the billing portal." });
        IPaymentProvider? provider = providers.Find(found.Provider);
        if (provider is null)
            return UseCaseResults.Conflict(new { code = "payment_provider_not_registered", message = $"The billing account's payment provider '{found.Provider}' is not available in this deployment." });
        if (!provider.Capabilities.CustomerPortal)
            return UseCaseResults.Conflict(new { code = "billing_portal_not_supported", message = $"Payment provider '{provider.Name}' has no customer portal. Pay open invoices through checkout." });
        string customer = found.Customer;

        try
        {
            PaymentRedirect redirect = await provider.OpenCustomerPortalAsync(customer, new Uri(links.Value.Build(providers.Options.PortalReturnPath)), cancellationToken);
            return UseCaseResults.Ok(new { provider = provider.Name, url = redirect.Url });
        }
        catch (PaymentProviderException exception)
        {
            logger.LogWarning("Payment provider {Provider} refused a portal session for tenant {TenantId}: {Reason}", provider.Name, tenant.TenantId, exception.Message);
            return UseCaseResults.Json(new { code = "payment_provider_unavailable", message = "The payment provider could not open the portal. Try again later." }, statusCode: 502);
        }
    }
}
