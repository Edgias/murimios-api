using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;

/// <summary>Response shapes for the payment routing use cases (task 28).</summary>
public static class PaymentRoutingViews
{
    public static object Provider(IPaymentProvider provider)
    {
        PaymentProviderCapabilities capabilities = provider.Capabilities;
        return new
        {
            key = provider.Name,
            countries = capabilities.Countries,
            currencies = capabilities.Currencies,
            methodKinds = capabilities.MethodKinds.Select(x => x.ToString()).ToArray(),
            capabilities.AutomaticRecurring,
            capabilities.HostedCheckout,
            capabilities.CustomerPortal,
            capabilities.Refunds,
            capabilities.PaymentRequests,
            statusPollSeconds = capabilities.StatusPollInterval?.TotalSeconds
        };
    }

    public static object Route(PaymentRoute route) => new
    {
        route.Id, route.CountryCode, route.Currency, route.Provider, route.Reason, route.CreatedAt, route.CreatedBy,
        route.RetiredAt, route.RetiredBy, route.RetiredReason, isDefault = route.CountryCode is null && route.Currency is null
    };

    public static object Assignment(TenantPaymentProvider assignment) => new
    {
        assignment.Id, assignment.Provider, source = assignment.Source.ToString(), assignment.Reason, assignment.AssignedAt, assignment.AssignedBy,
        assignment.EndedAt, assignment.EndedBy
    };

    public static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    public static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });
}
