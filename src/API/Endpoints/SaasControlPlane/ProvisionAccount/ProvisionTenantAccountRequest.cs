using System.Data;
using System.Text.Json;

using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.API.Endpoints.SaasControlPlane.ProvisionAccount;

/// <summary>
/// Set <paramref name="ApplyMarketProfile"/> to apply the country's market profile
/// (<c>GET /api/v1/reference-data/market-profiles</c>) to the tenant's regional settings. Billing currency
/// and time zone may then be left out and default to the profile's.
/// </summary>
public sealed record ProvisionTenantAccountRequest(Guid? Id, string LegalName, string DisplayName, string Slug, string CountryCode,
    string? BillingCurrency, string? TimeZone, bool? ApplyMarketProfile = null);
