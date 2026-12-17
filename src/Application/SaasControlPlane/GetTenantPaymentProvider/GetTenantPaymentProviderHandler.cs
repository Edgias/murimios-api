using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.GetTenantPaymentProvider;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using Routing = global::EdgIQ.MurimiOS.Application.Common.Payments.PaymentRouting;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

public sealed record GetTenantPaymentProviderQuery : IRequest<UseCaseResult>;

/// <summary>The tenant's current payment provider, its history, and what routing would choose today. Task 28.</summary>
public sealed class GetTenantPaymentProviderHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, PaymentProviders providers) : IRequestHandler<GetTenantPaymentProviderQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(GetTenantPaymentProviderQuery message, CancellationToken cancellationToken)
    {
        using IDisposable control = routing.EnterControlPlane();
        var account = await db.TenantAccounts.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (account is null) return UseCaseResults.NotFound(new { code = "tenant_account_required", message = "Provision the tenant account first." });
        List<TenantPaymentProvider> history = await db.TenantPaymentProviders.AsNoTracking().OrderByDescending(x => x.AssignedAt).ToListAsync(cancellationToken);
        PaymentRouteDecision routed = await Routing.RouteAsync(db, providers, account.CountryCode, account.BillingCurrency, cancellationToken);
        TenantPaymentProvider? current = history.FirstOrDefault(x => x.IsCurrent);
        return UseCaseResults.Ok(new
        {
            countryCode = account.CountryCode,
            billingCurrency = account.BillingCurrency,
            current = current is null ? null : PaymentRoutingViews.Assignment(current),
            routed = new { provider = routed.Provider, source = routed.Source.ToString(), routeId = routed.RouteId },
            history = history.Select(PaymentRoutingViews.Assignment).ToArray(),
            pendingPaymentRequests = await db.PaymentRequests.CountAsync(x => x.Status == PaymentRequestStatus.Pending, cancellationToken)
        });
    }
}
