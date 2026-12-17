using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.SaasControlPlane.Shared;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.SaasControlPlane.ChangeTenantPaymentProvider;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;
using PaymentRoute = global::EdgIQ.MurimiOS.Domain.PaymentRoute.PaymentRoute;
using Routing = global::EdgIQ.MurimiOS.Application.Common.Payments.PaymentRouting;
using TenantPaymentProvider = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProvider;
using TenantPaymentProviderSource = global::EdgIQ.MurimiOS.Domain.TenantPaymentProvider.TenantPaymentProviderSource;

/// <param name="Provider">A registered provider key, or null to take the tenant off payment providers (manual invoicing).</param>
public sealed record ChangeTenantPaymentProviderRequest(string? Provider, string Reason);

public sealed record ChangeTenantPaymentProviderCommand(ChangeTenantPaymentProviderRequest Request) : IRequest<UseCaseResult>;

/// <summary>Changes the tenant's payment provider: ends the current assignment and adds the next, with the operator and reason. Pending payment requests stay with the provider they were issued at. Task 28.</summary>
public sealed class ChangeTenantPaymentProviderHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, PaymentProviders providers,
    IRequestActorContext actor, TimeProvider time) : IRequestHandler<ChangeTenantPaymentProviderCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ChangeTenantPaymentProviderCommand message, CancellationToken cancellationToken)
    {
        ChangeTenantPaymentProviderRequest request = message.Request;
        if (string.IsNullOrWhiteSpace(request.Reason)) return PaymentRoutingViews.Bad("tenant_payment_provider_invalid", "A reason is required.");
        string? key = string.IsNullOrWhiteSpace(request.Provider) ? null : request.Provider.Trim().ToLowerInvariant();
        DateTimeOffset now = time.GetUtcNow();
        using IDisposable control = routing.EnterControlPlane();
        var account = await db.TenantAccounts.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (account is null) return UseCaseResults.NotFound(new { code = "tenant_account_required", message = "Provision the tenant account first." });
        if (key is not null)
        {
            IPaymentProvider? provider = providers.Find(key);
            if (provider is null) return PaymentRoutingViews.Bad("payment_provider_unknown", $"No payment provider '{key}' is registered.");
            if (!provider.Capabilities.CoversCountry(account.CountryCode) || !provider.Capabilities.CoversCurrency(account.BillingCurrency))
                return PaymentRoutingViews.Bad("payment_provider_not_supported", $"Payment provider '{key}' does not declare {account.CountryCode} / {account.BillingCurrency}.");
        }
        TenantPaymentProvider? current = await Routing.CurrentAssignmentAsync(db, cancellationToken);
        if (current is not null && current.Provider == key) return PaymentRoutingViews.Conflict("tenant_payment_provider_unchanged", "The tenant already uses this provider.");

        // Pending requests keep their provider: they finish or expire where they started.
        int inFlight = await db.PaymentRequests.CountAsync(x => x.Status == PaymentRequestStatus.Pending, cancellationToken);
        TenantPaymentProvider next;
        try
        {
            next = new TenantPaymentProvider(Guid.NewGuid(), key, TenantPaymentProviderSource.Operator, request.Reason, now, actor.Subject);
        }
        catch (ArgumentException exception)
        {
            return PaymentRoutingViews.Bad("tenant_payment_provider_invalid", exception.Message);
        }
        current?.End(now, actor.Subject);
        db.TenantPaymentProviders.Add(next);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return PaymentRoutingViews.Conflict("tenant_payment_provider_conflict", "The tenant's provider changed at the same time. Reload and try again.");
        }
        return UseCaseResults.Ok(new { previous = current is null ? null : PaymentRoutingViews.Assignment(current), current = PaymentRoutingViews.Assignment(next), pendingPaymentRequestsKept = inFlight });
    }
}
