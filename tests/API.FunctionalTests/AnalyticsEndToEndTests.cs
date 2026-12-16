using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EdgIQ.MurimiOS.Domain.BenchmarkCohortDefinition;
using EdgIQ.MurimiOS.Domain.AnalyticsRefreshRequest;
using EdgIQ.MurimiOS.Domain.AnalyticsDimensionSnapshot;
using EdgIQ.MurimiOS.Domain.PredictiveModelDefinition;
using EdgIQ.MurimiOS.Domain.AnalyticsForecastEvaluation;
using EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun;
using EdgIQ.MurimiOS.Domain.KpiDefinition;
using EdgIQ.MurimiOS.Domain.AnalyticsProjectionSchedule;
using EdgIQ.MurimiOS.Domain.BenchmarkEnrollment;
using EdgIQ.MurimiOS.Domain.AnalyticsRetentionPolicy;
using EdgIQ.MurimiOS.Domain.Common;


using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Data.Interceptors;

using EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Analytics;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using Npgsql;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using AnalyticsFact = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsFact;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using AnalyticsProjectionRun = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsProjectionRun;
using AnalyticsScheduleFrequency = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionSchedule.AnalyticsScheduleFrequency;
using AnalyticsRefreshRequest = global::EdgIQ.MurimiOS.Domain.AnalyticsRefreshRequest.AnalyticsRefreshRequest;
using AnalyticsRefreshRequestStatus = global::EdgIQ.MurimiOS.Domain.AnalyticsRefreshRequest.AnalyticsRefreshRequestStatus;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using ITenantContext = global::EdgIQ.MurimiOS.Application.Common.Abstractions.ITenantContext;
using PostgresAnalyticsMaintenanceStore = global::EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Analytics.PostgresAnalyticsMaintenanceStore;
using AnalyticsProjectionEngine = global::EdgIQ.MurimiOS.Infrastructure.BackgroundJobs.Analytics.AnalyticsProjectionEngine;
using TenantConnectionInterceptor = global::EdgIQ.MurimiOS.Infrastructure.Data.Interceptors.TenantConnectionInterceptor;

public sealed class AnalyticsEndToEndTests
{
    [IntegrationFact]
    public async Task Farm_domain_event_is_debounced_and_scheduled_as_a_revisioned_projection()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid();
        Guid farmId = Guid.NewGuid();
        Guid outboxId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId,
            name = "Event Refresh Integration Farm",
            code = $"ER{farmId:N}"[..12],
            countryCode = "ZW",
            timeZone = "Africa/Harare"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/analytics/farms/{farmId}/schedules", new
        {
            name = "Event-driven projection",
            frequency = (int)AnalyticsScheduleFrequency.Daily,
            lookbackDays = 45,
            currency = "USD",
            projectionVersion = "event-integration-v1",
            nextRunAt = DateTimeOffset.UtcNow.AddDays(1)
        })).StatusCode);

        await using (var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString))
        {
            await connection.OpenAsync();
            await using (var tenant = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection))
            {
                tenant.Parameters.AddWithValue("tenant", tenantId.ToString());
                await tenant.ExecuteNonQueryAsync();
            }
            await using var insert = new NpgsqlCommand("""
                insert into messaging.outbox_messages(
                    id,tenant_id,type,payload,occurred_at,processed_at,available_at,lock_id,locked_until,
                    dead_lettered_at,attempts,last_error)
                values(@id,@tenant,'CropPlan.FinancialRecorded',cast(@payload as jsonb),@occurred,null,@occurred,
                    null,null,null,0,null)
                """, connection);
            insert.Parameters.AddWithValue("id", outboxId);
            insert.Parameters.AddWithValue("tenant", tenantId);
            insert.Parameters.AddWithValue("payload", JsonSerializer.Serialize(new { farmId, amount = 125m }));
            insert.Parameters.AddWithValue("occurred", DateTimeOffset.UtcNow);
            Assert.Equal(1, await insert.ExecuteNonQueryAsync());
        }

        var store = new PostgresAnalyticsMaintenanceStore(MurimiApiFactory.ConnectionString);
        // The store schedules due refreshes for every tenant, so its return value counts other tests' work too.
        // Drain the backlog the way the worker does, then assert only on this tenant's rows.
        await DrainAsync(() => store.ScheduleEventRefreshesAsync(DateTimeOffset.UtcNow.AddMinutes(1), 1000, WorkerTenantScope.Unrestricted("primary"), default));
        await using PlatformDbContext db = CreateDb(tenantId);
        AnalyticsRefreshRequest request = await db.AnalyticsRefreshRequests.SingleAsync(x => x.SourceOutboxMessageId == outboxId);
        Assert.Equal(1, await db.AnalyticsProjectionRuns.CountAsync(x => x.FarmId == farmId && x.TriggerType == "event"));
        AnalyticsProjectionRun run = await db.AnalyticsProjectionRuns.SingleAsync(x => x.Id == request.ScheduledRunId);

        Assert.Equal(AnalyticsRefreshRequestStatus.Scheduled, request.Status);
        Assert.Equal("event", run.TriggerType);
        Assert.Equal(1, run.Revision);
        Assert.Equal(request.Id, run.SourceRefreshRequestId);
    }

    [IntegrationFact]
    public async Task Api_to_projection_to_warehouse_and_retention_round_trip_succeeds()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid();
        Guid farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);

        HttpResponseMessage farmResponse = await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId,
            name = "Analytics Integration Farm",
            code = $"AI{farmId:N}"[..12],
            countryCode = "ZW",
            timeZone = "Africa/Harare"
        });
        Assert.Equal(HttpStatusCode.Created, farmResponse.StatusCode);

        HttpResponseMessage projectionResponse = await client.PostAsJsonAsync($"/api/v1/analytics/farms/{farmId}/projections", new
        {
            periodStart = new DateOnly(2026, 1, 1),
            periodEnd = new DateOnly(2026, 8, 31),
            currency = "USD",
            projectionVersion = "integration-v1",
            scheduledFor = DateTimeOffset.Parse("2000-01-01T00:00:00Z")
        });
        Assert.Equal(HttpStatusCode.Created, projectionResponse.StatusCode);
        Guid runId = (await projectionResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var store = new PostgresAnalyticsMaintenanceStore(MurimiApiFactory.ConnectionString);
        await using PlatformDbContext db = CreateDb(tenantId);
        AnalyticsProjectionRun run = await db.AnalyticsProjectionRuns.SingleAsync(x => x.Id == runId);
        run.Start(DateTimeOffset.UtcNow);
        AnalyticsFact[] facts = await new AnalyticsProjectionEngine().BuildFactsAsync(run, db, default);
        decimal quality = facts.Length == 0 ? 0 : decimal.Round(facts.Average(x => x.DataQualityPercent), 2);
        DateTimeOffset completedAt = DateTimeOffset.UtcNow;
        db.AnalyticsFacts.AddRange(facts);
        run.Succeed(completedAt, facts.Length, quality);
        await db.SaveChangesAsync();
        Assert.True(facts.Length >= 3);
        await store.RefreshWarehouseAsync(completedAt, WorkerTenantScope.Unrestricted("primary"), default);
        int expectedRollups = facts.Select(x => (x.PeriodEnd, x.MetricCode, x.Unit, x.ValueKind)).Distinct().Count();
        Assert.Equal(expectedRollups, await CountForTenantAsync(tenantId,
            "select count(*) from analytics.farm_metric_rollups where farm_id=@id", farmId));

        JsonElement projectedFacts = await client.GetFromJsonAsync<JsonElement>($"/api/v1/analytics/farms/{farmId}/facts");
        Assert.True(projectedFacts.GetArrayLength() >= 3);
        Assert.Contains(projectedFacts.EnumerateArray(), x => x.GetProperty("metricCode").GetString() == "farm.gross_margin");

        HttpResponseMessage scheduleResponse = await client.PostAsJsonAsync($"/api/v1/analytics/farms/{farmId}/schedules", new
        {
            name = "Nightly integration schedule",
            frequency = (int)AnalyticsScheduleFrequency.Daily,
            lookbackDays = 30,
            currency = "USD",
            projectionVersion = "scheduled-integration-v1",
            nextRunAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });
        Assert.Equal(HttpStatusCode.Created, scheduleResponse.StatusCode);
        Guid scheduleId = (await scheduleResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await DrainAsync(() => store.ScheduleDueAsync(DateTimeOffset.UtcNow, 1000, WorkerTenantScope.Unrestricted("primary"), default));
        string scheduledBy = $"analytics-schedule:{scheduleId}";
        Assert.Equal(1, await db.AnalyticsProjectionRuns.CountAsync(x => x.RequestedBy == scheduledBy));

        HttpResponseMessage retentionResponse = await client.PostAsJsonAsync("/api/v1/analytics/retention-policies", new
        {
            rawSensorDays = 90,
            rawTelemetryDays = 180,
            failedProjectionDays = 365,
            nextRunAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });
        Assert.Equal(HttpStatusCode.Created, retentionResponse.StatusCode);
        Guid policyId = (await retentionResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await DrainAsync(() => store.RunDueRetentionAsync(DateTimeOffset.UtcNow, 100, WorkerTenantScope.Unrestricted("primary"), default));
        Assert.Equal(1, await CountForTenantAsync(tenantId,
            "select count(*) from analytics.retention_runs where policy_id=@id", policyId));
        JsonElement policies = await client.GetFromJsonAsync<JsonElement>("/api/v1/analytics/retention-policies");
        Assert.NotEqual(JsonValueKind.Null, policies[0].GetProperty("lastRunAt").ValueKind);
    }

    [IntegrationFact]
    public async Task Tagged_practices_flow_from_api_through_projection_to_practice_comparison()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid();
        Guid farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId,
            name = "Practice Integration Farm",
            code = $"PR{farmId:N}"[..12],
            countryCode = "ZW",
            timeZone = "Africa/Harare"
        })).StatusCode);

        Guid fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid(), seasonId = Guid.NewGuid();
        Guid noTillZoneId = Guid.NewGuid(), untaggedZoneId = Guid.NewGuid();
        await using (PlatformDbContext seed = CreateDb(tenantId))
        {
            var geometry = new GeometryFactory(new PrecisionModel(), 4326);
            MultiPolygon boundary = geometry.CreateMultiPolygon([geometry.CreatePolygon([new(31.01, -17.81),
                new(31.02, -17.81), new(31.02, -17.80), new(31.01, -17.80), new(31.01, -17.81)])]);
            seed.FarmFields.Add(new FarmField(fieldId, farmId, "Block A"));
            seed.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2026, 1, 1), "test"));
            seed.GrowingSeasons.Add(new GrowingSeason(seasonId, farmId, "Summer 2026", new DateOnly(2026, 1, 1),
                new DateOnly(2026, 6, 30), GrowingSeasonStatus.Active));
            seed.CropZones.Add(new CropZone(noTillZoneId, seasonId, fieldId, boundaryId, "No-till maize", "Maize", null, boundary));
            seed.CropZones.Add(new CropZone(untaggedZoneId, seasonId, fieldId, boundaryId, "Other maize", "Maize", null, boundary));
            DateTimeOffset harvested = DateTimeOffset.Parse("2026-05-15T10:00:00Z");
            seed.HarvestLots.Add(new HarvestLot(Guid.NewGuid(), noTillZoneId, "PR-1", 9_000, "kg", harvested, Guid.NewGuid(), null));
            seed.HarvestLots.Add(new HarvestLot(Guid.NewGuid(), untaggedZoneId, "PR-2", 6_000, "kg", harvested, Guid.NewGuid(), null));
            await seed.SaveChangesAsync();
        }

        HttpResponseMessage tagged = await client.PutAsJsonAsync(
            $"/api/v1/crop-zones/{noTillZoneId}/practices/tillage", new { practiceCode = "no_till", notes = "Direct drilled" });
        Assert.Equal(HttpStatusCode.OK, tagged.StatusCode);
        JsonElement practices = await client.GetFromJsonAsync<JsonElement>($"/api/v1/crop-zones/{noTillZoneId}/practices");
        Assert.Equal("no_till", practices.GetProperty("practices")[0].GetProperty("practiceCode").GetString());

        HttpResponseMessage projectionResponse = await client.PostAsJsonAsync($"/api/v1/analytics/farms/{farmId}/projections", new
        {
            periodStart = new DateOnly(2026, 1, 1),
            periodEnd = new DateOnly(2026, 8, 31),
            currency = "USD",
            projectionVersion = "practice-integration-v1",
            scheduledFor = DateTimeOffset.Parse("2000-01-01T00:00:00Z")
        });
        Assert.Equal(HttpStatusCode.Created, projectionResponse.StatusCode);
        Guid runId = (await projectionResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            var engine = new AnalyticsProjectionEngine();
            AnalyticsProjectionRun run = await db.AnalyticsProjectionRuns.SingleAsync(x => x.Id == runId);
            run.Start(DateTimeOffset.UtcNow);
            AnalyticsFact[] facts = await engine.BuildFactsAsync(run, db, default);
            db.AnalyticsPracticeDimensions.AddRange(await engine.BuildPracticeDimensionsAsync(run, facts, db, default));
            db.AnalyticsFacts.AddRange(facts);
            run.Succeed(DateTimeOffset.UtcNow, facts.Length, 75);
            await db.SaveChangesAsync();
        }

        JsonElement comparison = await client.GetFromJsonAsync<JsonElement>(
            $"/api/v1/analytics/comparisons/practices?metricCode=crop.yield.kg_per_ha&category=tillage" +
            $"&from=2026-01-01&to=2026-08-31&farmId={farmId}&crop=maize");
        JsonElement[] groups = comparison.GetProperty("groups").EnumerateArray().ToArray();
        Assert.Equal(2, groups.Length);
        JsonElement noTill = groups.Single(x => x.GetProperty("practiceCode").GetString() == "no_till");
        JsonElement unspecified = groups.Single(x => x.GetProperty("isUnspecified").GetBoolean());
        Assert.True(noTill.GetProperty("average").GetDecimal() > unspecified.GetProperty("average").GetDecimal());
        Assert.True(noTill.GetProperty("lowSample").GetBoolean());
        Assert.Equal(1, noTill.GetProperty("cropZones").GetInt32());
        Assert.Equal(0, comparison.GetProperty("excludedFactsWithoutPracticeDimension").GetInt32());
    }

    /// <summary>
    /// Runs a global maintenance step until it reports no more work, as the worker loop does. Earlier tests and
    /// earlier runs against the same database leave recurring schedules and retention policies that come due
    /// again a day later, so a single bounded batch may not reach the rows this test created.
    /// </summary>
    internal static async Task DrainAsync(Func<Task<int>> step)
    {
        for (int pass = 0; pass < 50; pass++)
        {
            if (await step() == 0)
            {
                return;
            }
        }

        Assert.Fail("Analytics maintenance did not drain within 50 batches.");
    }

    internal static async Task<long> CountForTenantAsync(Guid tenantId, string sql, Guid id)
    {
        await using var connection = new NpgsqlConnection(MurimiApiFactory.ConnectionString);
        await connection.OpenAsync();
        await using (var tenant = new NpgsqlCommand("select set_config('app.tenant_id',@tenant,false)", connection))
        {
            tenant.Parameters.AddWithValue("tenant", tenantId.ToString());
            await tenant.ExecuteNonQueryAsync();
        }

        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static PlatformDbContext CreateDb(Guid tenantId)
    {
        var tenant = new TestTenantContext(tenantId);
        var interceptor = new TenantConnectionInterceptor(tenant);
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(MurimiApiFactory.ConnectionString, npgsql => npgsql.UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(interceptor)
            .Options;
        return new PlatformDbContext(options, tenant);
    }

    private sealed class TestTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }
}
