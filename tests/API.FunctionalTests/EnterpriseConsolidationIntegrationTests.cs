using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using EdgIQ.MurimiOS.Domain.FinanceOpeningBalance;
using EdgIQ.MurimiOS.Domain.IntercompanyEliminationRule;
using EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun;
using EdgIQ.MurimiOS.Domain.LegalCompany;
using EdgIQ.MurimiOS.Domain.CostCentre;
using EdgIQ.MurimiOS.Domain.FinanceTransaction;
using EdgIQ.MurimiOS.Domain.AccountingImportBatch;
using EdgIQ.MurimiOS.Domain.AccountingReconciliation;
using EdgIQ.MurimiOS.Domain.LabourCostEntry;
using EdgIQ.MurimiOS.Domain.MachineryCostEntry;
using EdgIQ.MurimiOS.Domain.OrganisationNode;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using CostCentreType = global::EdgIQ.MurimiOS.Domain.CostCentre.CostCentreType;
using ConsolidationEntryStatus = global::EdgIQ.MurimiOS.Domain.EnterpriseConsolidationRun.ConsolidationEntryStatus;
using CostAllocationMethod = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.CostAllocationMethod;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;
using FinanceSourceType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceSourceType;
using OrganisationNodeType = global::EdgIQ.MurimiOS.Domain.OrganisationNode.OrganisationNodeType;

public sealed class EnterpriseConsolidationIntegrationTests
{
    [IntegrationFact]
    public async Task Legal_companies_intercompany_ledgers_and_elimination_snapshot_round_trip()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid(); using HttpClient client = factory.CreateTenantClient(tenantId);
        Guid rootId = await CreateNodeAsync(client, null, "Integration Holding", OrganisationNodeType.Organisation);
        Guid sellerNodeId = await CreateNodeAsync(client, rootId, "Seller Legal Entity", OrganisationNodeType.Organisation);
        Guid buyerNodeId = await CreateNodeAsync(client, rootId, "Buyer Legal Entity", OrganisationNodeType.Organisation);
        Guid sellerFarmId = Guid.NewGuid(); Guid buyerFarmId = Guid.NewGuid();
        await CreateFarmAsync(client, sellerFarmId, sellerNodeId, "Seller Integration Farm", "ICS");
        await CreateFarmAsync(client, buyerFarmId, buyerNodeId, "Buyer Integration Farm", "ICB");
        Guid sellerCompanyId = await CreateCompanyAsync(client, sellerNodeId, "SELLCO", "REG-SELL");
        Guid buyerCompanyId = await CreateCompanyAsync(client, buyerNodeId, "BUYCO", "REG-BUY");
        Guid sellerCentreId = await CreateCentreAsync(client, sellerFarmId, "SELL-REV");
        Guid buyerCentreId = await CreateCentreAsync(client, buyerFarmId, "BUY-EXP");
        DateTimeOffset occurred = DateTimeOffset.Parse("2026-09-02T10:00:00Z");
        await PostTransactionAsync(client, sellerFarmId, sellerCentreId, FinanceEntryType.Revenue, 100m,
            "IC-SELL-001", buyerCompanyId, "GROUP-GRAIN-001", occurred);
        await PostTransactionAsync(client, buyerFarmId, buyerCentreId, FinanceEntryType.Expense, 98m,
            "IC-BUY-001", sellerCompanyId, "GROUP-GRAIN-001", occurred);

        HttpResponseMessage ruleResponse = await client.PostAsJsonAsync("/api/v1/enterprise/elimination-rules", new
        {
            consolidationOrganisationNodeId = rootId, sellerCompanyId, buyerCompanyId,
            ruleKey = "internal-grain", ruleVersion = 1, name = "Internal grain sales", currency = "USD",
            balancingTolerance = 0.50m, effectiveFrom = new DateOnly(2026, 1, 1), effectiveTo = (DateOnly?)null
        });
        Assert.Equal(HttpStatusCode.Created, ruleResponse.StatusCode);
        Guid ruleId = (await ruleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/enterprise/elimination-rules/{ruleId}/approve",
            new { approvalReference = "BOARD-FIN-2026-09" })).StatusCode);

        DateTimeOffset from = DateTimeOffset.Parse("2026-09-01T00:00:00Z");
        DateTimeOffset to = DateTimeOffset.Parse("2026-09-03T00:00:00Z");
        HttpResponseMessage consolidationResponse = await client.PostAsJsonAsync(
            $"/api/v1/enterprise/organisations/{rootId}/consolidations", new { periodStart = from, periodEnd = to, currency = "USD" });
        Assert.Equal(HttpStatusCode.Created, consolidationResponse.StatusCode);
        JsonElement result = await consolidationResponse.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement run = result.GetProperty("run");
        Assert.Equal(98m, run.GetProperty("eliminatedRevenue").GetDecimal());
        Assert.Equal(2m, run.GetProperty("consolidatedRevenue").GetDecimal());
        Assert.Equal(0m, run.GetProperty("consolidatedExpenses").GetDecimal());
        Assert.Equal(1, run.GetProperty("exceptionCount").GetInt32());
        Assert.Equal((int)ConsolidationEntryStatus.Exception,
            result.GetProperty("entries")[0].GetProperty("status").GetInt32());
        Guid runId = run.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/enterprise/consolidations/{runId}")).StatusCode);

        string profitabilityUrl = $"/api/v1/finance/organisation/{rootId}/profitability?from={Uri.EscapeDataString(from.ToString("O"))}&to={Uri.EscapeDataString(to.ToString("O"))}&currency=USD";
        JsonElement profitability = await client.GetFromJsonAsync<JsonElement>(profitabilityUrl);
        Assert.Equal(runId, profitability.GetProperty("latestConsolidation").GetProperty("id").GetGuid());
    }

    [IntegrationFact]
    public async Task Foreign_currency_ledgers_are_translated_at_recorded_rates_under_forced_rls()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid(); using HttpClient client = factory.CreateTenantClient(tenantId);
        Guid rootId = await CreateNodeAsync(client, null, "FX Holding", OrganisationNodeType.Organisation);
        Guid sellerNodeId = await CreateNodeAsync(client, rootId, "FX Seller Entity", OrganisationNodeType.Organisation);
        Guid buyerNodeId = await CreateNodeAsync(client, rootId, "FX Buyer Entity", OrganisationNodeType.Organisation);
        Guid sellerFarmId = Guid.NewGuid(); Guid buyerFarmId = Guid.NewGuid();
        await CreateFarmAsync(client, sellerFarmId, sellerNodeId, "FX Seller Farm", "FXS");
        await CreateFarmAsync(client, buyerFarmId, buyerNodeId, "FX Buyer Farm", "FXB");
        Guid sellerCompanyId = await CreateCompanyAsync(client, sellerNodeId, "FXSELL", "REG-FXS");
        Guid buyerCompanyId = await CreateCompanyAsync(client, buyerNodeId, "FXBUY", "REG-FXB");
        Guid sellerCentreId = await CreateCentreAsync(client, sellerFarmId, "FX-SELL-REV", "ZAR");
        Guid buyerCentreId = await CreateCentreAsync(client, buyerFarmId, "FX-BUY-EXP");
        DateTimeOffset sold = DateTimeOffset.Parse("2026-09-02T10:00:00Z");
        DateTimeOffset bought = DateTimeOffset.Parse("2026-09-04T10:00:00Z");
        await PostTransactionAsync(client, sellerFarmId, sellerCentreId, FinanceEntryType.Revenue, 1800m,
            "FX-SELL-001", buyerCompanyId, "GROUP-FX-001", sold, "ZAR");
        await PostTransactionAsync(client, buyerFarmId, buyerCentreId, FinanceEntryType.Expense, 100.08m,
            "FX-BUY-001", sellerCompanyId, "GROUP-FX-001", bought);
        HttpResponseMessage ruleResponse = await client.PostAsJsonAsync("/api/v1/enterprise/elimination-rules", new
        {
            consolidationOrganisationNodeId = rootId, sellerCompanyId, buyerCompanyId,
            ruleKey = "fx-grain", ruleVersion = 1, name = "Cross-border grain", currency = "USD",
            balancingTolerance = 0.50m, effectiveFrom = new DateOnly(2026, 1, 1), effectiveTo = (DateOnly?)null
        });
        Guid ruleId = (await ruleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync($"/api/v1/enterprise/elimination-rules/{ruleId}/approve",
            new { approvalReference = "BOARD-FX-2026-09" })).StatusCode);
        DateTimeOffset from = DateTimeOffset.Parse("2026-09-01T00:00:00Z");
        DateTimeOffset to = DateTimeOffset.Parse("2026-09-05T00:00:00Z");
        string consolidationUrl = $"/api/v1/enterprise/organisations/{rootId}/consolidations";

        HttpResponseMessage missing = await client.PostAsJsonAsync(consolidationUrl, new { periodStart = from, periodEnd = to, currency = "USD" });
        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);
        JsonElement missingBody = await missing.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("exchange_rate_missing", missingBody.GetProperty("code").GetString());
        JsonElement missingRate = Assert.Single(missingBody.GetProperty("missingRates").EnumerateArray());
        Assert.Equal("ZAR", missingRate.GetProperty("baseCurrency").GetString());
        Assert.Equal("USD", missingRate.GetProperty("quoteCurrency").GetString());
        Assert.Equal("2026-09-02", missingRate.GetProperty("date").GetString());

        Guid keyedId = await RecordRateAsync(client, new { baseCurrency = "ZAR", quoteCurrency = "USD", rate = 0.0505m,
            effectiveDate = new DateOnly(2026, 9, 1), source = "SARB fixing" });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/v1/finance/exchange-rates", new
        { baseCurrency = "ZAR", quoteCurrency = "USD", rate = 0.0550m, effectiveDate = new DateOnly(2026, 9, 1), source = "SARB fixing" })).StatusCode);
        Guid correctedId = await RecordRateAsync(client, new { baseCurrency = "ZAR", quoteCurrency = "USD", rate = 0.0550m,
            effectiveDate = new DateOnly(2026, 9, 1), source = "SARB fixing", supersedesId = keyedId, correctionReason = "Keyed the wrong fixing." });
        Guid laterId = await RecordRateAsync(client, new { baseCurrency = "ZAR", quoteCurrency = "USD", rate = 0.0556m,
            effectiveDate = new DateOnly(2026, 9, 4), source = "SARB fixing" });
        JsonElement current = await client.GetFromJsonAsync<JsonElement>("/api/v1/finance/exchange-rates?baseCurrency=ZAR&quoteCurrency=USD");
        Assert.Equal([laterId, correctedId], current.EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToArray());
        JsonElement history = await client.GetFromJsonAsync<JsonElement>("/api/v1/finance/exchange-rates?baseCurrency=ZAR&includeSuperseded=true");
        Assert.Equal(3, history.GetArrayLength());
        Assert.Contains(history.EnumerateArray(), x => x.GetProperty("id").GetGuid() == keyedId
            && x.GetProperty("supersededById").GetGuid() == correctedId);

        HttpResponseMessage response = await client.PostAsJsonAsync(consolidationUrl, new { periodStart = from, periodEnd = to, currency = "USD" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>();
        JsonElement run = result.GetProperty("run");
        Assert.Equal(99.00m, run.GetProperty("grossRevenue").GetDecimal());
        Assert.Equal(99.00m, run.GetProperty("eliminatedRevenue").GetDecimal());
        Assert.Equal(0, run.GetProperty("exceptionCount").GetInt32());
        JsonElement entry = Assert.Single(result.GetProperty("entries").EnumerateArray());
        Assert.Equal(0m, entry.GetProperty("difference").GetDecimal());
        JsonElement translation = Assert.Single(result.GetProperty("translations").EnumerateArray());
        Assert.Equal(correctedId, translation.GetProperty("exchangeRateId").GetGuid());
        Assert.Equal(1800m, translation.GetProperty("originalAmount").GetDecimal());
        Assert.Equal(99.00m, translation.GetProperty("translatedAmount").GetDecimal());
        JsonElement translationDifference = Assert.Single(result.GetProperty("translationDifferences").EnumerateArray());
        Assert.Equal(-1.08m, translationDifference.GetProperty("amount").GetDecimal());
        Guid runId = run.GetProperty("id").GetGuid();
        JsonElement stored = await client.GetFromJsonAsync<JsonElement>($"/api/v1/enterprise/consolidations/{runId}");
        Assert.Equal(1, stored.GetProperty("translations").GetArrayLength());
        Assert.Equal(1, stored.GetProperty("translationDifferences").GetArrayLength());

        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using (var flags = new NpgsqlCommand("""
            select bool_and(c.relrowsecurity and c.relforcerowsecurity) from pg_class c
            join pg_namespace n on n.oid=c.relnamespace where n.nspname='finance'
            and c.relname in ('exchange_rates','consolidation_currency_translations','consolidation_translation_differences')
            """, connection))
            Assert.True((bool)(await flags.ExecuteScalarAsync())!);
        Assert.Equal(3L, await CountRatesAsync(connection, tenantId));
        Assert.Equal(0L, await CountRatesAsync(connection, Guid.NewGuid()));
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync();
        await SetTenantAsync(connection, tenantId, transaction);
        await using var update = new NpgsqlCommand("update finance.exchange_rates set rate=1 where id=@id", connection, transaction);
        update.Parameters.AddWithValue("id", laterId);
        Assert.Equal("55000", (await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync())).SqlState);
        await transaction.RollbackAsync();
    }

    private static async Task<Guid> RecordRateAsync(HttpClient client, object request)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/finance/exchange-rates", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<long> CountRatesAsync(NpgsqlConnection connection, Guid tenantId)
    {
        await SetTenantAsync(connection, tenantId, null);
        await using var count = new NpgsqlCommand("select count(*) from finance.exchange_rates", connection);
        return (long)(await count.ExecuteScalarAsync())!;
    }

    private static async Task SetTenantAsync(NpgsqlConnection connection, Guid tenantId, NpgsqlTransaction? transaction)
    {
        await using var command = new NpgsqlCommand("select set_config('app.tenant_id', @tenant, false)", connection, transaction);
        command.Parameters.AddWithValue("tenant", tenantId.ToString());
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<Guid> CreateNodeAsync(HttpClient client, Guid? parentId, string name, OrganisationNodeType type)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/organisation/nodes", new { parentId, name, nodeType = (int)type });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task CreateFarmAsync(HttpClient client, Guid id, Guid parentId, string name, string prefix)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/farms", new
        { id, parentOrganisationNodeId = parentId, name, code = $"{prefix}{id:N}"[..12], countryCode = "ZW", timeZone = "Africa/Harare" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<Guid> CreateCompanyAsync(HttpClient client, Guid organisationNodeId, string code, string registration)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/enterprise/legal-companies", new
        {
            organisationNodeId, companyCode = code, legalName = $"{code} Limited", registrationNumber = registration,
            taxIdentifier = $"TIN-{registration}", countryCode = "ZW", functionalCurrency = "USD",
            effectiveFrom = new DateOnly(2026, 1, 1)
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateCentreAsync(HttpClient client, Guid farmId, string code, string currency = "USD")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/finance/farms/{farmId}/cost-centres", new
        { code, name = code, type = (int)CostCentreType.Farm, targetId = farmId, currency });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    private static async Task PostTransactionAsync(HttpClient client, Guid farmId, Guid centreId,
        FinanceEntryType type, decimal amount, string reference, Guid counterpartyCompanyId,
        string intercompanyReference, DateTimeOffset occurredAt, string currency = "USD")
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/finance/farms/{farmId}/transactions", new
        {
            entryType = (int)type, category = "Grain", amount, currency, occurredAt,
            sourceType = (int)FinanceSourceType.Manual, sourceId = (Guid?)null, reference,
            counterparty = "Group company", description = "Intercompany integration test",
            allocations = new[] { new { costCentreId = centreId, amount, method = (int)CostAllocationMethod.Direct, percentage = (decimal?)100m, notes = "Intercompany" } },
            counterpartyLegalCompanyId = counterpartyCompanyId, intercompanyReference
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }
}
