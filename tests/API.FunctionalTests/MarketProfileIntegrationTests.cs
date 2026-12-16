using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using EdgIQ.MurimiOS.Domain.Common;
using EdgIQ.MurimiOS.Domain.MarketProfile;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using CostCentreType = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentreType;
using CostAllocationMethod = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocationMethod;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using MarketProfile = global::EdgIQ.MurimiOS.Domain.MarketProfile.MarketProfile;
using OrganisationNodeType = global::EdgIQ.MurimiOS.Domain.OrganisationNode.OrganisationNodeType;

public sealed class MarketProfileIntegrationTests
{
    [IntegrationFact]
    public async Task Provisioning_applies_the_market_profile_of_every_launch_country()
    {
        await using var factory = new MurimiApiFactory();
        foreach (MarketProfile profile in MarketProfiles.All)
        {
            Guid tenantId = Guid.NewGuid();
            using HttpClient client = factory.CreateTenantClient(tenantId);
            HttpResponseMessage provisioned = await ProvisionAsync(client, profile.CountryCode, applyMarketProfile: true);
            Assert.True(provisioned.StatusCode == HttpStatusCode.Created, $"{profile.CountryCode}: {await provisioned.Content.ReadAsStringAsync()}");
            JsonElement account = await provisioned.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(profile.DefaultCurrency, account.GetProperty("billingCurrency").GetString());
            Assert.Equal(profile.DefaultTimeZone, account.GetProperty("timeZone").GetString());

            // The account is still provisioning (API locked), so read the tenant's settings row directly.
            StoredSettings settings = Assert.IsType<StoredSettings>(await ReadSettingsAsync(tenantId));
            Assert.Equal(new StoredSettings(profile.CountryCode, profile.DefaultCurrency, profile.DefaultLocale, profile.DefaultTimeZone,
                profile.CropYearStartMonth, profile.AreaUnit, profile.MassUnit, profile.VolumeUnit, profile.TemperatureUnit,
                string.Join(',', profile.SecondaryCurrencies), MarketProfiles.CatalogueVersion), settings);
        }
    }

    [IntegrationFact]
    public async Task Provisioning_without_a_profile_is_unchanged_and_an_unknown_country_is_rejected()
    {
        await using var factory = new MurimiApiFactory();
        Guid plainTenantId = Guid.NewGuid();
        using HttpClient plain = factory.CreateTenantClient(plainTenantId);
        Assert.Equal(HttpStatusCode.Created, (await ProvisionAsync(plain, "ZW", applyMarketProfile: null, "USD", "Africa/Harare")).StatusCode);
        Assert.Null(await ReadSettingsAsync(plainTenantId));

        using HttpClient unknown = factory.CreateTenantClient(Guid.NewGuid());
        HttpResponseMessage rejected = await ProvisionAsync(unknown, "BR", applyMarketProfile: true);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("market_profile_unknown", (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await unknown.GetAsync("/api/v1/saas/account")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await unknown.GetAsync("/api/v1/settings/regional")).StatusCode);

        JsonElement catalogue = await unknown.GetFromJsonAsync<JsonElement>("/api/v1/reference-data/market-profiles?locale=en-KE");
        Assert.Equal(MarketProfiles.CatalogueVersion, catalogue.GetProperty("catalogueVersion").GetString());
        Assert.Equal("en", catalogue.GetProperty("culture").GetString());
        Assert.Equal(35, catalogue.GetProperty("profiles").GetArrayLength());
        JsonElement uganda = catalogue.GetProperty("profiles").EnumerateArray().Single(x => x.GetProperty("countryCode").GetString() == "UG");
        Assert.Equal("Uganda", uganda.GetProperty("countryName").GetString());
        Assert.Equal("East Africa", uganda.GetProperty("regionName").GetString());
        Assert.Equal(0, uganda.GetProperty("currencyMinorUnits").GetProperty("UGX").GetInt32());
    }

    [IntegrationFact]
    public async Task Dual_currency_tenant_keeps_each_transaction_in_its_currency_and_translates_only_when_asked()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient client = factory.CreateTenantClient(Guid.NewGuid());
        // Profile values for Zimbabwe through the settings API (a provisioned account stays locked until billed).
        HttpResponseMessage put = await PutProfileSettingsAsync(client, MarketProfiles.Find("ZW")!, ["zwg"]);
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        JsonElement settings = await client.GetFromJsonAsync<JsonElement>("/api/v1/settings/regional");
        Assert.Equal(2, settings.GetProperty("currencyMinorUnits").GetProperty("ZWG").GetInt32());
        Assert.Equal("USD", settings.GetProperty("currencyCode").GetString());
        Assert.Equal(["ZWG"], settings.GetProperty("secondaryCurrencies").EnumerateArray().Select(x => x.GetString()!).ToArray());

        Guid rootId = await CreateNodeAsync(client, "Dual Currency Holding");
        Guid farmId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        { id = farmId, parentOrganisationNodeId = rootId, name = "Dual Currency Farm", code = $"DC{farmId:N}"[..12], countryCode = "ZW", timeZone = "Africa/Harare" })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/enterprise/legal-companies", new
        {
            organisationNodeId = rootId, companyCode = "DUALCO", legalName = "Dual Currency Farming (Private) Limited", registrationNumber = "REG-DUAL",
            taxIdentifier = "TIN-DUAL", countryCode = "ZW", functionalCurrency = "USD", effectiveFrom = new DateOnly(2026, 1, 1)
        })).StatusCode);
        Guid usdCentre = await CreateCentreAsync(client, farmId, "DC-USD", "USD");
        Guid zwgCentre = await CreateCentreAsync(client, farmId, "DC-ZWG", "ZWG");
        DateTimeOffset occurred = DateTimeOffset.Parse("2026-10-02T10:00:00Z");
        JsonElement usd = await PostTransactionAsync(client, farmId, usdCentre, FinanceEntryType.Revenue, 120.505m, "USD", "DC-USD-001", occurred);
        JsonElement zwg = await PostTransactionAsync(client, farmId, zwgCentre, FinanceEntryType.Revenue, 3300m, "ZWG", "DC-ZWG-001", occurred);
        await PostTransactionAsync(client, farmId, zwgCentre, FinanceEntryType.Expense, 1100.25m, "ZWG", "DC-ZWG-002", occurred);
        Assert.Equal("USD", usd.GetProperty("currency").GetString());
        Assert.Equal(120.51m, usd.GetProperty("amount").GetDecimal());
        Assert.Equal("ZWG", zwg.GetProperty("currency").GetString());

        string from = Uri.EscapeDataString("2026-10-01T00:00:00Z"); string to = Uri.EscapeDataString("2026-10-03T00:00:00Z");
        JsonElement usdReport = await client.GetFromJsonAsync<JsonElement>($"/api/v1/finance/farms/{farmId}/profitability?from={from}&to={to}&currency=USD");
        Assert.Equal("USD", usdReport.GetProperty("currency").GetString());
        Assert.Equal(120.51m, usdReport.GetProperty("revenue").GetDecimal());
        Assert.Equal(0m, usdReport.GetProperty("expenses").GetDecimal());
        JsonElement zwgReport = await client.GetFromJsonAsync<JsonElement>($"/api/v1/finance/farms/{farmId}/profitability?from={from}&to={to}&currency=ZWG");
        Assert.Equal("ZWG", zwgReport.GetProperty("currency").GetString());
        Assert.Equal(3300m, zwgReport.GetProperty("revenue").GetDecimal());
        Assert.Equal(1100.25m, zwgReport.GetProperty("expenses").GetDecimal());

        // Translation happens only when a consolidation is asked for in a presentation currency (task 09).
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/finance/exchange-rates", new
        { baseCurrency = "ZWG", quoteCurrency = "USD", rate = 0.0372m, effectiveDate = new DateOnly(2026, 10, 1), source = "RBZ interbank" })).StatusCode);
        HttpResponseMessage consolidated = await client.PostAsJsonAsync($"/api/v1/enterprise/organisations/{rootId}/consolidations", new
        { periodStart = DateTimeOffset.Parse("2026-10-01T00:00:00Z"), periodEnd = DateTimeOffset.Parse("2026-10-03T00:00:00Z"), currency = "USD" });
        Assert.True(consolidated.StatusCode == HttpStatusCode.Created, await consolidated.Content.ReadAsStringAsync());
        JsonElement run = (await consolidated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("run");
        Assert.Equal(120.51m + 122.76m, run.GetProperty("consolidatedRevenue").GetDecimal());
        Assert.Equal(40.93m, run.GetProperty("consolidatedExpenses").GetDecimal());
    }

    [IntegrationFact]
    public async Task Zero_decimal_currency_is_stored_in_whole_units()
    {
        await using var factory = new MurimiApiFactory();
        using HttpClient client = factory.CreateTenantClient(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.OK, (await PutProfileSettingsAsync(client, MarketProfiles.Find("UG")!, null)).StatusCode);
        Guid rootId = await CreateNodeAsync(client, "Uganda Holding");
        Guid farmId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        { id = farmId, parentOrganisationNodeId = rootId, name = "Kampala Farm", code = $"UG{farmId:N}"[..12], countryCode = "UG", timeZone = "Africa/Kampala" })).StatusCode);
        Guid centre = await CreateCentreAsync(client, farmId, "UG-OPS", "UGX");
        JsonElement transaction = await PostTransactionAsync(client, farmId, centre, FinanceEntryType.Expense, 150_000.5m, "UGX", "UG-001",
            DateTimeOffset.Parse("2026-10-02T10:00:00Z"), allocationAmount: 150_000.5m);
        Assert.Equal(150_001m, transaction.GetProperty("amount").GetDecimal());
    }

    [IntegrationFact]
    public async Task Database_rounding_function_matches_the_iso_minor_units()
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("MURIMIOS_TEST_CONNECTION") ?? MurimiApiFactory.DefaultConnection);
        await connection.OpenAsync();
        foreach (Iso4217Currency currency in Iso4217.All)
        {
            await using var command = new NpgsqlCommand("select finance.currency_stored_decimals(@code)", connection);
            command.Parameters.AddWithValue("code", currency.Code);
            Assert.True(Iso4217.StoredDecimals(currency.Code) == (int)(await command.ExecuteScalarAsync())!, currency.Code);
        }
    }

    private static Task<HttpResponseMessage> ProvisionAsync(HttpClient client, string countryCode, bool? applyMarketProfile,
        string? billingCurrency = null, string? timeZone = null)
    {
        Guid marker = Guid.NewGuid();
        return client.PostAsJsonAsync("/api/v1/saas/account", new
        {
            legalName = $"Market {countryCode} Farm", displayName = $"Market {countryCode}", slug = $"market-{marker:N}",
            countryCode, billingCurrency, timeZone, applyMarketProfile
        });
    }

    private sealed record StoredSettings(string Country, string Currency, string Locale, string TimeZone, int CropYearStartMonth,
        string AreaUnit, string MassUnit, string VolumeUnit, string TemperatureUnit, string SecondaryCurrencies, string? ProfileVersion);

    private static async Task<StoredSettings?> ReadSettingsAsync(Guid tenantId)
    {
        await using var connection = new NpgsqlConnection(Environment.GetEnvironmentVariable("MURIMIOS_TEST_CONNECTION") ?? MurimiApiFactory.DefaultConnection);
        await connection.OpenAsync();
        await using (var tenant = new NpgsqlCommand("select set_config('app.tenant_id', @tenant, false)", connection))
        {
            tenant.Parameters.AddWithValue("tenant", tenantId.ToString());
            await tenant.ExecuteNonQueryAsync();
        }
        await using var command = new NpgsqlCommand("""
            select country_code, currency_code, locale, time_zone, crop_year_start_month, area_unit, mass_unit, volume_unit,
                   temperature_unit, array_to_string(secondary_currencies, ','), market_profile_version
            from configuration.tenant_regional_settings
            """, connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new StoredSettings(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt32(4),
            reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8), reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetString(10));
    }

    private static Task<HttpResponseMessage> PutProfileSettingsAsync(HttpClient client, MarketProfile profile, string[]? secondaryCurrencies) =>
        client.PutAsJsonAsync("/api/v1/settings/regional", new
        {
            countryCode = profile.CountryCode, currencyCode = profile.DefaultCurrency, locale = profile.DefaultLocale,
            timeZone = profile.DefaultTimeZone, cropYearStartMonth = profile.CropYearStartMonth, areaUnit = profile.AreaUnit,
            massUnit = profile.MassUnit, volumeUnit = profile.VolumeUnit, temperatureUnit = profile.TemperatureUnit, secondaryCurrencies
        });

    private static async Task<Guid> CreateNodeAsync(HttpClient client, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/organisation/nodes",
            new { parentId = (Guid?)null, name, nodeType = (int)OrganisationNodeType.Organisation });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateCentreAsync(HttpClient client, Guid farmId, string code, string currency)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/finance/farms/{farmId}/cost-centres", new
        { code, name = code, type = (int)CostCentreType.Farm, targetId = farmId, currency });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> PostTransactionAsync(HttpClient client, Guid farmId, Guid centreId, FinanceEntryType type,
        decimal amount, string currency, string reference, DateTimeOffset occurredAt, decimal? allocationAmount = null)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/finance/farms/{farmId}/transactions", new
        {
            entryType = (int)type, category = "Grain", amount, currency, occurredAt,
            sourceType = (int)FinanceSourceType.Manual, sourceId = (Guid?)null, reference,
            counterparty = "Buyer", description = "Market profile integration test",
            allocations = new[] { new { costCentreId = centreId, amount = allocationAmount ?? amount, method = (int)CostAllocationMethod.Direct, percentage = (decimal?)100m, notes = "Direct" } }
        });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
