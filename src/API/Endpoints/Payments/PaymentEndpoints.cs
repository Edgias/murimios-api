using System.Text;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.API.Infrastructure;
using App = global::EdgIQ.MurimiOS.Application.Payments;

namespace EdgIQ.MurimiOS.API.Endpoints.Payments;
using PlatformPermissions = global::EdgIQ.MurimiOS.Domain.TenantMembership.PlatformPermissions;

/// <summary>
/// Self-service subscription checkout and billing portal for a tenant's owners, and the provider webhook.
/// Both redirect to provider-hosted pages; card details never reach MurimiOS. See docs/payments.md.
/// </summary>
public static class PaymentEndpoints
{
    public const string WebhookPathPrefix = "/api/v1/payments/webhooks";
    private const int MaximumWebhookBytes = 512 * 1024;

    public static void MapPaymentEndpoints(RouteGroupBuilder api)
    {
        RouteGroupBuilder billing = api.MapGroup("/saas/billing").WithTags("Payments");
        billing.MapPost("/checkout", async Task<IResult> (StartCheckoutRequest request, ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.StartCheckout.StartCheckoutCommand(request.PlanVersionId, request.BillingEmail), ct)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasBillingManage);
        billing.MapPost("/portal", async Task<IResult> (ISender sender, CancellationToken ct) =>
            (await sender.Send(new App.OpenPortal.OpenPortalCommand(), ct)).ToHttpResult())
            .RequireAuthorization(PlatformPermissions.SaasBillingManage);

        // Tenant-free and unauthenticated: the provider's signature is the authentication.
        api.MapPost("/payments/webhooks/{provider}", async Task<IResult> (string provider, HttpRequest request, ISender sender, CancellationToken ct) =>
        {
            if (request.ContentLength > MaximumWebhookBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            char[] buffer = new char[MaximumWebhookBytes + 1];
            int read = await reader.ReadBlockAsync(buffer, ct);
            if (read > MaximumWebhookBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var headers = request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            return (await sender.Send(new App.ReceiveWebhook.ReceiveWebhookCommand(provider, new string(buffer, 0, read), headers), ct)).ToHttpResult();
        }).AllowAnonymous().WithTags("Payments").Accepts<object>("application/json");
    }
}

public sealed record StartCheckoutRequest(Guid PlanVersionId, string? BillingEmail);
