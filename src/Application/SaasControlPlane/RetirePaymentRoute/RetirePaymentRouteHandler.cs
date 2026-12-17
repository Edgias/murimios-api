using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.RetirePaymentRoute;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using Routing = global::EdgIQ.MurimiOS.Application.Common.Payments.PaymentRouting;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

public sealed record RetirePaymentRouteRequest(string? CountryCode, string? Currency, string Reason);

public sealed record RetirePaymentRouteCommand(RetirePaymentRouteRequest Request) : IRequest<UseCaseResult>;

/// <summary>Retires the active route for a country and/or currency so that a less specific route applies. Task 28.</summary>
public sealed class RetirePaymentRouteHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, IRequestActorContext actor, TimeProvider time) : IRequestHandler<RetirePaymentRouteCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RetirePaymentRouteCommand message, CancellationToken cancellationToken)
    {
        RetirePaymentRouteRequest request = message.Request;
        if (string.IsNullOrWhiteSpace(request.Reason)) return PaymentRoutingViews.Bad("payment_route_invalid", "A reason is required.");
        string? country = string.IsNullOrWhiteSpace(request.CountryCode) ? null : request.CountryCode.Trim().ToUpperInvariant();
        string? currency = string.IsNullOrWhiteSpace(request.Currency) ? null : request.Currency.Trim().ToUpperInvariant();
        using IDisposable control = routing.EnterControlPlane();
        PaymentRoute? current = await ActiveRouteAsync(country, currency, cancellationToken);
        if (current is null) return UseCaseResults.NotFound(new { code = "payment_route_not_found", message = "No active route has this country and currency." });
        current.Retire(time.GetUtcNow(), actor.Subject, request.Reason);
        await db.SaveChangesAsync(cancellationToken);
        return UseCaseResults.Ok(PaymentRoutingViews.Route(current));
    }

    private Task<PaymentRoute?> ActiveRouteAsync(string? country, string? currency, CancellationToken cancellationToken)
        => db.PaymentRoutes.SingleOrDefaultAsync(x => x.RetiredAt == null && x.CountryCode == country && x.Currency == currency, cancellationToken);
}
