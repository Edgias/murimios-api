using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using EdgIQ.Dispatcher;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
namespace EdgIQ.MurimiOS.Application.SaasControlPlane.ProvisionAccount;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

/// <summary>
/// With <paramref name="ApplyMarketProfile"/> true, the country's market profile sets the tenant's regional
/// settings, and a missing billing currency or time zone is taken from the profile.
/// </summary>
public sealed record ProvisionTenantAccountRequest(Guid? Id, string LegalName, string DisplayName, string Slug, string CountryCode,
    string? BillingCurrency, string? TimeZone, bool? ApplyMarketProfile = null);
