using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.SetPaymentRoute;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using Routing = global::EdgIQ.MurimiOS.Application.Common.Payments.PaymentRouting;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

/// <param name="CountryCode">ISO alpha-2, or null for any country.</param>
/// <param name="Currency">ISO alpha-3, or null for any currency.</param>
/// <param name="Provider">A registered provider key, or null for "no payment provider" (manual invoicing).</param>
public sealed record SetPaymentRouteRequest(string? CountryCode, string? Currency, string? Provider, string Reason);

public sealed record SetPaymentRouteCommand(SetPaymentRouteRequest Request) : IRequest<UseCaseResult>;

/// <summary>Sets the provider for a country and/or currency: retires the active row for that key and adds a new one. Only tenants routed afterwards are affected; existing tenants keep their provider. Task 28.</summary>
public sealed class SetPaymentRouteHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, PaymentProviders providers,
    IRequestActorContext actor, TimeProvider time) : IRequestHandler<SetPaymentRouteCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(SetPaymentRouteCommand message, CancellationToken cancellationToken)
    {
        SetPaymentRouteRequest request = message.Request;
        DateTimeOffset now = time.GetUtcNow();
        PaymentRoute route;
        try
        {
            route = new PaymentRoute(Guid.NewGuid(), request.CountryCode, request.Currency, request.Provider, request.Reason, now, actor.Subject);
        }
        catch (ArgumentException exception)
        {
            return PaymentRoutingViews.Bad("payment_route_invalid", exception.Message);
        }
        if (route.Provider is { } key)
        {
            IPaymentProvider? provider = providers.Find(key);
            if (provider is null) return PaymentRoutingViews.Bad("payment_provider_unknown", $"No payment provider '{key}' is registered.");
            if (route.CountryCode is { } country && !provider.Capabilities.CoversCountry(country))
                return PaymentRoutingViews.Bad("payment_provider_country_not_supported", $"Payment provider '{key}' does not declare {country}.");
            if (route.Currency is { } currency && !provider.Capabilities.CoversCurrency(currency))
                return PaymentRoutingViews.Bad("payment_provider_currency_not_supported", $"Payment provider '{key}' does not declare {currency}.");
        }

        using IDisposable control = routing.EnterControlPlane();
        PaymentRoute? current = await ActiveRouteAsync(route.CountryCode, route.Currency, cancellationToken);
        if (current is not null)
        {
            if (current.Provider == route.Provider) return PaymentRoutingViews.Conflict("payment_route_unchanged", "The active route already names this provider.");
            current.Retire(now, actor.Subject, $"Replaced: {route.Reason}");
        }
        db.PaymentRoutes.Add(route);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return PaymentRoutingViews.Conflict("payment_route_conflict", "Another operator changed this route at the same time. Reload and try again.");
        }
        return UseCaseResults.Ok(PaymentRoutingViews.Route(route));
    }

    private Task<PaymentRoute?> ActiveRouteAsync(string? country, string? currency, CancellationToken cancellationToken)
        => db.PaymentRoutes.SingleOrDefaultAsync(x => x.RetiredAt == null && x.CountryCode == country && x.Currency == currency, cancellationToken);
}
