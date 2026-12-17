using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.ListPaymentRoutes;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using Routing = global::EdgIQ.MurimiOS.Application.Common.Payments.PaymentRouting;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

public sealed record ListPaymentRoutesQuery(bool IncludeRetired) : IRequest<UseCaseResult>;

/// <summary>Lists the payment routing table and every registered provider with its declared capabilities. Task 28.</summary>
public sealed class ListPaymentRoutesHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, PaymentProviders providers) : IRequestHandler<ListPaymentRoutesQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListPaymentRoutesQuery message, CancellationToken cancellationToken)
    {
        using IDisposable control = routing.EnterControlPlane();
        List<PaymentRoute> routes = await db.PaymentRoutes.AsNoTracking().Where(x => message.IncludeRetired || x.RetiredAt == null)
            .OrderBy(x => x.CountryCode).ThenBy(x => x.Currency).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return UseCaseResults.Ok(new
        {
            defaultProvider = providers.Default?.Name,
            providers = providers.All.Select(PaymentRoutingViews.Provider).ToArray(),
            routes = routes.Select(PaymentRoutingViews.Route).ToArray()
        });
    }
}
