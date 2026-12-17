using EdgIQ.MurimiOS.API.Infrastructure;
using static EdgIQ.MurimiOS.API.Endpoints.SaasControlPlane.SaasControlPlaneEndpoints;

namespace EdgIQ.MurimiOS.API.Endpoints.SaasControlPlane.PaymentRouting;
using App = global::EdgIQ.MurimiOS.Application.SaasControlPlane;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

/// <summary>
/// Platform-operator payment routing (task 28): the country/currency routing table and the current tenant's
/// provider. See docs/payments.md.
/// </summary>
internal static class PaymentRoutingEndpoints
{
    internal static void Map(IEndpointRouteBuilder group)
    {
        group.MapGet("/payments/routes", async Task<IResult> (bool? includeRetired, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ListPaymentRoutes.ListPaymentRoutesQuery(includeRetired == true), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasRead, PlatformOperatorPolicy);
        group.MapPut("/payments/routes", async Task<IResult> (SetPaymentRouteRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.SetPaymentRoute.SetPaymentRouteCommand(new App.SetPaymentRoute.SetPaymentRouteRequest(
                request.CountryCode, request.Currency, request.Provider, request.Reason)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasManage, PlatformOperatorPolicy);
        group.MapPost("/payments/routes/retire", async Task<IResult> (RetirePaymentRouteRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.RetirePaymentRoute.RetirePaymentRouteCommand(new App.RetirePaymentRoute.RetirePaymentRouteRequest(
                request.CountryCode, request.Currency, request.Reason)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasManage, PlatformOperatorPolicy);
        group.MapGet("/billing/provider", async Task<IResult> (EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.GetTenantPaymentProvider.GetTenantPaymentProviderQuery(), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasRead, PlatformOperatorPolicy);
        group.MapPut("/billing/provider", async Task<IResult> (ChangeTenantPaymentProviderRequest request, EdgIQ.Dispatcher.ISender sender, CancellationToken cancellationToken) =>
            (await sender.Send(new App.ChangeTenantPaymentProvider.ChangeTenantPaymentProviderCommand(new App.ChangeTenantPaymentProvider.ChangeTenantPaymentProviderRequest(
                request.Provider, request.Reason)), cancellationToken)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasBillingManage, PlatformOperatorPolicy);
    }
}

/// <param name="CountryCode">ISO alpha-2, or null for any country.</param>
/// <param name="Currency">ISO alpha-3, or null for any currency.</param>
/// <param name="Provider">A registered provider key, or null for no payment provider (manual invoicing).</param>
public sealed record SetPaymentRouteRequest(string? CountryCode, string? Currency, string? Provider, string Reason);

public sealed record RetirePaymentRouteRequest(string? CountryCode, string? Currency, string Reason);

/// <param name="Provider">A registered provider key, or null for no payment provider (manual invoicing).</param>
public sealed record ChangeTenantPaymentProviderRequest(string? Provider, string Reason);
