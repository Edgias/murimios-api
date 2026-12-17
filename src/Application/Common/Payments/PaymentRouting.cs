using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Payments;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

/// <summary>Where a provider choice came from.</summary>
public enum PaymentRouteSource
{
    /// <summary>A routing row for the country and/or currency.</summary>
    Route = 1,
    /// <summary>The routing row with neither country nor currency.</summary>
    DefaultRoute = 2,
    /// <summary><c>Payments:Provider</c>, because no routing row matched.</summary>
    Configuration = 3,
    /// <summary>Nothing matched and no default is configured.</summary>
    None = 4,
    /// <summary>The tenant's current assignment.</summary>
    Assignment = 5
}

/// <param name="Provider">The provider key, or null for "no payment provider".</param>
public sealed record PaymentRouteDecision(string? Provider, PaymentRouteSource Source, Guid? RouteId);

/// <summary>
/// Chooses the payment provider for a tenant (task 28). The tenant's current assignment wins; without one the
/// most specific active routing row for its country and billing currency decides (country and currency, then
/// country, then currency, then the platform default row), and without any row <c>Payments:Provider</c>.
/// Routing only affects tenants without an assignment, so a routing change never moves an existing tenant or
/// an in-flight payment. Callers must be inside <see cref="TenantDatabaseRoutingScope.EnterControlPlane"/>.
/// </summary>
public static class PaymentRouting
{
    public const string RoutingActor = "payments:routing";

    public static async Task<PaymentRouteDecision> RouteAsync(IPlatformDbContext db, PaymentProviders providers, string countryCode, string currency,
        CancellationToken cancellationToken)
    {
        string country = countryCode.Trim().ToUpperInvariant();
        string code = currency.Trim().ToUpperInvariant();
        List<PaymentRoute> candidates = await db.PaymentRoutes.AsNoTracking()
            .Where(x => x.RetiredAt == null && (x.CountryCode == null || x.CountryCode == country) && (x.Currency == null || x.Currency == code))
            .ToListAsync(cancellationToken);
        PaymentRoute? best = candidates.Where(x => x.Matches(country, code)).OrderByDescending(x => x.Specificity).ThenBy(x => x.CreatedAt).FirstOrDefault();
        if (best is not null) return new(best.Provider, best.Specificity == 0 ? PaymentRouteSource.DefaultRoute : PaymentRouteSource.Route, best.Id);
        IPaymentProvider? fallback = providers.Default;
        return fallback is null ? new(null, PaymentRouteSource.None, null) : new(fallback.Name, PaymentRouteSource.Configuration, null);
    }

    public static Task<TenantPaymentProvider?> CurrentAssignmentAsync(IPlatformDbContext db, CancellationToken cancellationToken)
        => db.TenantPaymentProviders.SingleOrDefaultAsync(x => x.EndedAt == null, cancellationToken);

    /// <summary>
    /// The provider for the current tenant. When the tenant has no assignment and routing names a provider, a
    /// <see cref="TenantPaymentProviderSource.Routing"/> assignment is added to the change tracker (the caller
    /// saves), so the choice stays fixed for the tenant from then on. "No provider" is not stored: the tenant is
    /// routed again next time, which lets a route added later take effect.
    /// </summary>
    public static async Task<PaymentRouteDecision> ForTenantAsync(IPlatformDbContext db, PaymentProviders providers, string countryCode, string currency,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        TenantPaymentProvider? current = await CurrentAssignmentAsync(db, cancellationToken);
        if (current is not null) return new(current.Provider, PaymentRouteSource.Assignment, null);
        PaymentRouteDecision decision = await RouteAsync(db, providers, countryCode, currency, cancellationToken);
        if (decision.Provider is not null)
            db.TenantPaymentProviders.Add(new TenantPaymentProvider(Guid.NewGuid(), decision.Provider, TenantPaymentProviderSource.Routing,
                $"Routed for {countryCode.ToUpperInvariant()} / {currency.ToUpperInvariant()} by {decision.Source}.", now, RoutingActor));
        return decision;
    }
}
