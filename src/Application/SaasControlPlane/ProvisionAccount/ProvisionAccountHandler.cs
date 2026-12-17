using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;
using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;
namespace EdgIQ.MurimiOS.Application.SaasControlPlane.ProvisionAccount;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;
using MarketProfile = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfile;
using MarketProfiles = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfiles;
using TenantRegionalSettings = global::EdgIQ.MurimiOS.Domain.TenantRegionalSettings.TenantRegionalSettings;

public sealed class ProvisionAccountHandler(IPlatformDbContext db, TenantDatabaseRoutingScope routing, IRequestActorContext actor) : IRequestHandler<ProvisionAccountCommand, UseCaseResult>
{
    public Task<UseCaseResult> Handle(ProvisionAccountCommand message, CancellationToken cancellationToken) => ProvisionAccountAsync(message.request, db, routing, actor, cancellationToken);

    private static async Task<UseCaseResult> ProvisionAccountAsync(ProvisionTenantAccountRequest request, IPlatformDbContext db,
        TenantDatabaseRoutingScope routing, IRequestActorContext actor, CancellationToken ct)
    {
        using (routing.EnterControlPlane())
        {
            if (await db.TenantAccounts.AnyAsync(ct)) return Conflict("tenant_account_exists", "This tenant already has a SaaS account.");
        }

        MarketProfile? profile = null;
        if (request.ApplyMarketProfile == true)
        {
            profile = MarketProfiles.Find(request.CountryCode);
            if (profile is null)
                return Bad("market_profile_unknown", $"No market profile exists for country '{request.CountryCode}'. See /api/v1/reference-data/market-profiles.");
        }
        string? billingCurrency = request.BillingCurrency ?? profile?.DefaultCurrency;
        string? timeZone = request.TimeZone ?? profile?.DefaultTimeZone;
        if (billingCurrency is null || timeZone is null)
            return Bad("tenant_account_invalid", "A billing currency and time zone are required unless a market profile is applied.");

        TenantAccount account;
        TenantRegionalSettings? profileSettings = null;
        try
        {
            account = new TenantAccount(Id(request.Id), request.LegalName, request.DisplayName, request.Slug,
                request.CountryCode, billingCurrency, timeZone, DateTimeOffset.UtcNow, actor.Subject);
            // Build the settings before anything is saved, so an invalid combination saves nothing.
            if (profile is not null)
                profileSettings = TenantRegionalSettings.FromMarketProfile(Guid.NewGuid(), profile, timeZone: timeZone);
        }
        catch (ArgumentException e) { return Bad("tenant_account_invalid", e.Message); }

        using (routing.EnterControlPlane())
        {
            db.TenantAccounts.Add(account); await db.SaveChangesAsync(ct);
        }

        // Regional settings live in the tenant's own database, outside the control-plane scope.
        if (profile is not null && profileSettings is not null)
        {
            TenantRegionalSettings? existing = await db.TenantRegionalSettings.SingleOrDefaultAsync(ct);
            if (existing is null) db.TenantRegionalSettings.Add(profileSettings);
            else existing.ApplyMarketProfile(profile, timeZone: timeZone);
            await db.SaveChangesAsync(ct);
        }
        return UseCaseResults.Created("/api/v1/saas/account", account);
    }


    private static Guid Id(Guid? value) => value is { } id && id != Guid.Empty ? id : Guid.NewGuid();

    private static UseCaseResult Bad(string code, string message) => UseCaseResults.BadRequest(new { code, message });

    private static UseCaseResult Conflict(string code, string message) => UseCaseResults.Conflict(new { code, message });

}
