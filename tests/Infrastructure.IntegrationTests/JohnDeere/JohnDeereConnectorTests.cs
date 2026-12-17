using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Imports;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Domain.EquipmentAsset;
using EdgIQ.MurimiOS.Domain.IntegrationFeed;
using EdgIQ.MurimiOS.Domain.MachineryTaskFile;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.JohnDeere;
using EquipmentAsset = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentAsset;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;
using IntegrationTargetType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationTargetType;

/// <summary>
/// Task 20: the John Deere Operations Center connector against recorded fixtures and a fake HTTP handler.
/// Covers unit conversion, mapping per operation type, pagination, token refresh, rate limiting, request budgets,
/// duplicate delivery and idempotent re-sync. Nothing here calls Deere.
/// </summary>
public sealed class JohnDeereConnectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);
    private const decimal Acre = 0.40468564224m;
    private const decimal Gallon = 3.785411784m;

    [Theory]
    [InlineData("10", "ac", "4.046856")]
    [InlineData("2.5", "ha", "2.5")]
    [InlineData("50000", "m2", "5")]
    public void Areas_convert_to_hectares(string value, string unit, string hectares) =>
        Assert.Equal(decimal.Parse(hectares, System.Globalization.CultureInfo.InvariantCulture), DeereUnits.Hectares(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), unit));

    [Fact]
    public void Quantities_and_rates_convert_to_canonical_units_and_unsafe_units_are_left_out()
    {
        Assert.Equal((Math.Round(10 * Gallon, 6), "L"), DeereUnits.Quantity(10, "gal"));
        Assert.Equal((Math.Round(100 * 0.45359237m, 6), "kg"), DeereUnits.Quantity(100, "lb"));
        Assert.Equal((72_000m, "kg"), DeereUnits.Quantity(72, "t"));
        Assert.Equal((5_000m, "each"), DeereUnits.Quantity(5, "ksds"));
        Assert.Equal((Math.Round(1 * Gallon / Acre, 6), "L"), DeereUnits.RatePerHectare(1, "gal1ac-1"));
        Assert.Equal((Math.Round(34_000m / Acre, 6), "each"), DeereUnits.RatePerHectare(34_000, "seeds1ac-1"));
        Assert.Equal((150m, "kg"), DeereUnits.RatePerHectare(150, "kg1ha-1"));
        Assert.Null(DeereUnits.Quantity(100, "bu"));
        Assert.Null(DeereUnits.RatePerHectare(180, "bu1ac-1"));
        Assert.Null(DeereUnits.Quantity(12, "prcnt"));
        Assert.Null(DeereUnits.Hectares(3, "gal"));
    }

    [Fact]
    public void Seeding_maps_varieties_with_rates_per_hectare()
    {
        ProviderFieldOperationValue seeding = Operations(JohnDeereFixtures.F1Operations, "F1")[0];
        Assert.Equal("Seeding", seeding.OperationType);
        Assert.Equal(Math.Round(40 * Acre, 6), seeding.AreaHectares);
        ProviderOperationProduct seed = Assert.Single(seeding.Products);
        Assert.Equal("P1197", seed.Name);
        Assert.Equal("each", seed.Unit);
        Assert.Equal(1_360_000m, seed.TotalQuantity);
        Assert.Equal(Math.Round(34_000m / Acre, 6), seed.RatePerHectare);
        Assert.False(seed.IsOutput);
        ProviderEquipmentValue tractor = Assert.Single(seeding.Machines);
        Assert.Equal("5001", tractor.ExternalId);
        Assert.Equal(JohnDeereFixtures.TractorSerial, tractor.SerialNumber);
        Assert.Equal(EquipmentType.Tractor, tractor.Type);
        Assert.Empty(seeding.Warnings);
    }

    [Fact]
    public void Application_excludes_the_carrier_and_converts_gallons_per_acre()
    {
        ProviderFieldOperationValue application = Operations(JohnDeereFixtures.F1Operations, "F1")[1];
        Assert.Equal("Application", application.OperationType);
        ProviderOperationProduct product = Assert.Single(application.Products);
        Assert.Equal("Roundup PowerMAX", product.Name);
        Assert.Equal("L", product.Unit);
        Assert.Equal(Math.Round(32 * Gallon, 6), product.TotalQuantity);
        Assert.Equal(Math.Round(0.8m * Gallon / Acre, 6), product.RatePerHectare);
        Assert.Empty(application.Machines);
    }

    [Fact]
    public void Harvest_is_an_output_in_kilograms_and_bushels_are_never_guessed()
    {
        ProviderFieldOperationValue harvest = Operations(JohnDeereFixtures.F2OperationsPage1, "F2")[0];
        Assert.Equal("Harvest", harvest.OperationType);
        ProviderOperationProduct grain = Assert.Single(harvest.Products);
        Assert.True(grain.IsOutput);
        Assert.Equal(("SOYBEANS", 72_000m, 3_600m, "kg"), (grain.Name, grain.TotalQuantity!.Value, grain.RatePerHectare!.Value, grain.Unit));
        Assert.Equal(EquipmentType.Harvester, Assert.Single(harvest.Machines).Type);

        string bushels = JohnDeereFixtures.F2OperationsPage1.Replace("\"value\":72,\"unitId\":\"t\"", "\"value\":2600,\"unitId\":\"bu\"");
        ProviderFieldOperationValue inBushels = Operations(bushels, "F2")[0];
        Assert.Null(Assert.Single(inBushels.Products).TotalQuantity);
        Assert.Contains(inBushels.Warnings, x => x.Contains("bushels", StringComparison.Ordinal));
    }

    [Fact]
    public void Tillage_keeps_area_and_time_and_unsupported_operation_types_are_skipped()
    {
        ProviderFieldOperationValue[] page = Operations(JohnDeereFixtures.F2OperationsPage2, "F2");
        ProviderFieldOperationValue tillage = Assert.Single(page);
        Assert.Equal("Tillage", tillage.OperationType);
        Assert.Equal(20m, tillage.AreaHectares);
        Assert.Empty(tillage.Products);
        Assert.Equal(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero), tillage.EndedAt);
    }

    [Fact]
    public void Boundary_maps_rings_to_a_closed_geojson_multipolygon_with_its_hole()
    {
        JsonElement field = Values(JohnDeereFixtures.FieldsPage1)[0];
        ProviderFieldBoundary boundary = JohnDeereMapping.Boundary(field)!;
        Assert.Equal(("b-1", "F1", "North 40"), (boundary.ExternalBoundaryId, boundary.ExternalFieldId, boundary.FieldName));
        Assert.Equal(Math.Round(40 * Acre, 6), boundary.AreaHectares);
        using JsonDocument geometry = JsonDocument.Parse(boundary.GeoJsonGeometry);
        Assert.Equal("MultiPolygon", geometry.RootElement.GetProperty("type").GetString());
        JsonElement polygon = geometry.RootElement.GetProperty("coordinates")[0];
        Assert.Equal(2, polygon.GetArrayLength());
        JsonElement shell = polygon[0];
        Assert.Equal(5, shell.GetArrayLength());
        Assert.Equal(31.0, shell[0][0].GetDouble());
        Assert.Equal(-17.8, shell[0][1].GetDouble());
        Assert.Equal(shell[0].GetRawText(), shell[4].GetRawText());
    }

    [Fact]
    public void Equipment_and_fleet_telemetry_map_serials_engine_hours_fuel_and_location()
    {
        JsonElement[] equipment = Values(JohnDeereFixtures.Equipment);
        ProviderEquipmentValue tractor = JohnDeereMapping.Equipment(equipment[0])!;
        Assert.Equal(("5001", "8370R", "JOHN DEERE", "8370R", 2023), (tractor.ExternalId, tractor.Name, tractor.Manufacturer, tractor.Model, tractor.ModelYear!.Value));
        Assert.Equal(["RG6135A123456"], tractor.AlternateSerials);
        Assert.Equal(EquipmentType.Implement, JohnDeereMapping.Equipment(equipment[1])!.Type);
        Assert.Null(JohnDeereMapping.Equipment(equipment[2]));

        using JsonDocument fleet = JsonDocument.Parse(JohnDeereFixtures.FleetPage1);
        ProviderRecord record = JohnDeereMapping.Telemetry(fleet.RootElement.GetProperty("Fleet").GetProperty("Equipment")[0])!;
        var telemetry = Assert.IsType<ProviderMachineTelemetryValue>(record.Normalized);
        Assert.Equal((JohnDeereFixtures.TractorSerial, 1234.5m, 62m), (telemetry.SerialNumber, telemetry.EngineHours!.Value, telemetry.FuelLevelPercent!.Value));
        Assert.Equal((-17.795, 31.005), (telemetry.Latitude!.Value, telemetry.Longitude!.Value));
        Assert.Equal("aemp:1RW8370RCKD012345:20261216T100000Z", record.ExternalRecordId);
    }

    [Fact]
    public async Task Boundaries_follow_next_page_links_and_resume_from_the_checkpoint_when_the_budget_runs_out()
    {
        var harness = new Harness();
        ProviderIngestionResult first = await harness.IngestAsync("""{"resource":"boundaries","maxRequests":1}""");
        Assert.Equal("b-1", Assert.IsType<ProviderFieldBoundarySetValue>(Assert.Single(first.Records).Normalized).Boundaries[0].ExternalBoundaryId);
        Assert.Equal(JohnDeereFixtures.FieldsPage2, JsonDocument.Parse(first.CheckpointJson!).RootElement.GetProperty("next").GetString());
        Assert.Equal(1, first.RequestUnits);

        ProviderIngestionResult second = await harness.IngestAsync("""{"resource":"boundaries","maxRequests":1}""", first.CheckpointJson);
        Assert.Equal("b-2", Assert.IsType<ProviderFieldBoundarySetValue>(Assert.Single(second.Records).Normalized).Boundaries[0].ExternalBoundaryId);
        Assert.Equal(JsonValueKind.Null, JsonDocument.Parse(second.CheckpointJson!).RootElement.GetProperty("next").ValueKind);
        Assert.All(harness.Http.Requests, x => Assert.Equal("application/vnd.deere.axiom.v3+json", x.Accept));
    }

    [Fact]
    public async Task Operations_walk_every_field_and_page_and_a_budget_stop_keeps_the_position()
    {
        var harness = new Harness();
        ProviderIngestionResult all = await harness.IngestAsync("""{"resource":"fieldOperations"}""");
        Assert.Equal(["operation:op-seed-1", "operation:op-app-1", "operation:op-harvest-1", "operation:op-till-1"],
            all.Records.Select(x => x.ExternalRecordId).ToArray());
        Assert.Equal("R4045", Assert.Single(((ProviderFieldOperationValue)all.Records[1].Normalized).Machines).Name);
        JsonElement done = JsonDocument.Parse(all.CheckpointJson!).RootElement;
        Assert.Equal("2026-11-23T12:00:00Z", done.GetProperty("since").GetString());
        Assert.Contains(harness.Http.Requests, x => x.Uri.Contains("startDate=2026-11-13T12%3A00%3A00Z", StringComparison.Ordinal)
            || x.Uri.Contains("startDate=2026-11-13T12:00:00Z", StringComparison.Ordinal));

        var limited = new Harness();
        ProviderIngestionResult partial = await limited.IngestAsync("""{"resource":"fieldOperations","maxRequests":3}""");
        Assert.Equal(["operation:op-seed-1", "operation:op-app-1"], partial.Records.Select(x => x.ExternalRecordId).ToArray());
        JsonElement stopped = JsonDocument.Parse(partial.CheckpointJson!).RootElement;
        Assert.Equal(JohnDeereFixtures.FieldsPage2, stopped.GetProperty("fieldsPage").GetString());
        Assert.Equal(0, stopped.GetProperty("fieldIndex").GetInt32());
        Assert.Equal("2026-11-16T12:00:00Z", stopped.GetProperty("since").GetString());
        ProviderIngestionResult rest = await limited.IngestAsync("""{"resource":"fieldOperations"}""", partial.CheckpointJson);
        Assert.Equal(["operation:op-harvest-1", "operation:op-till-1"], rest.Records.Select(x => x.ExternalRecordId).ToArray());
    }

    [Fact]
    public async Task A_401_refreshes_the_token_once_and_retries_with_the_new_token()
    {
        var harness = new Harness();
        harness.Http.Once("/isg/equipment", HttpStatusCode.Unauthorized, "{}");
        ProviderIngestionResult result = await harness.IngestAsync("""{"resource":"equipment"}""");
        Assert.Equal(2, result.Records.Count);
        Assert.Equal(1, harness.Tokens.Refreshes);
        Assert.Equal(["Bearer access-1", "Bearer access-2"], harness.Http.Requests.Select(x => x.Authorization).ToArray());
        Assert.Equal(0, JsonDocument.Parse(result.CheckpointJson!).RootElement.GetProperty("pageOffset").GetInt32());

        harness.Http.Once("/isg/equipment", HttpStatusCode.Unauthorized, "{}");
        harness.Http.Once("/isg/equipment", HttpStatusCode.Unauthorized, "{}");
        var denied = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal("john_deere_request_failed", denied.Code);
        Assert.DoesNotContain("access-", denied.Message);
    }

    [Fact]
    public async Task Rate_limits_wait_briefly_inline_or_fail_the_job_as_retriable()
    {
        var harness = new Harness();
        harness.Http.Once("/isg/equipment", HttpStatusCode.TooManyRequests, "{}", retryAfterSeconds: 0);
        ProviderIngestionResult result = await harness.IngestAsync("""{"resource":"equipment"}""");
        Assert.Equal(2, result.Records.Count);
        Assert.Equal(17, result.RateLimitRemaining);

        harness.Http.Once("/isg/equipment", HttpStatusCode.TooManyRequests, "{}", retryAfterSeconds: 120);
        var throttled = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal(("john_deere_rate_limited", true, 429), (throttled.Code, throttled.Retriable, throttled.HttpStatusCode));

        harness.Http.Once("/isg/equipment", HttpStatusCode.Forbidden, "{}");
        var forbidden = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal(("john_deere_access_denied", false), (forbidden.Code, forbidden.Retriable));
    }

    [Fact]
    public async Task Links_off_deere_hosts_are_refused_so_the_token_never_leaves_deere()
    {
        var harness = new Harness();
        harness.Http.Routes[JohnDeereFixtures.FieldsPage1Path] = JohnDeereFixtures.FieldsPage1.Replace(
            JohnDeereFixtures.FieldsPage2, "https://attacker.example/steal");
        var refused = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"boundaries"}"""));
        Assert.Equal("john_deere_link_untrusted", refused.Code);
        Assert.DoesNotContain(harness.Http.Requests, x => x.Uri.Contains("attacker", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Organisations_list_shows_which_are_shared_with_the_application()
    {
        var harness = new Harness();
        var directory = new JohnDeereAccountDirectory(harness.Client);
        IReadOnlyList<ProviderAccount> accounts = await directory.ListAccountsAsync(harness.Tokens.Access("access-1"), CancellationToken.None);
        Assert.Equal([("4321", true), ("9876", false)], accounts.Select(x => (x.Id, x.IsConnected)).ToArray());
        Assert.StartsWith("https://connections.deere.com/", accounts[1].ConnectUrl);
    }

    [Fact]
    public async Task Work_order_push_creates_a_deere_file_then_uploads_the_archive()
    {
        var harness = new Harness();
        harness.Http.Once("/platform/organizations/4321/files", HttpStatusCode.Created, "", location: $"{JohnDeereFixtures.Platform}/files/778899");
        harness.Http.Routes["/platform/files/778899"] = "";
        var transfer = new JohnDeereTaskFileTransfer(harness.Client);
        ProviderFileDelivery delivery = await transfer.SendAsync(harness.Tokens.Access("access-1"), "Spray / North 40 (work order).zip", [1, 2, 3],
            CancellationToken.None);
        Assert.Equal("778899", delivery.ExternalFileId);
        Assert.Equal([("POST", "/platform/organizations/4321/files"), ("PUT", "/platform/files/778899")],
            harness.Http.Requests.Select(x => (x.Method, new Uri(x.Uri).AbsolutePath)).ToArray());
        Assert.Equal("""{"name":"Spray  North 40 work order.zip"}""", harness.Http.Requests[0].Body);
        Assert.Equal(3, harness.Http.Requests[1].BodyLength);
    }

    [Fact]
    public async Task One_sync_creates_equipment_a_boundary_preview_staged_operations_and_telemetry_and_a_second_sync_creates_nothing()
    {
        await using var sync = await SyncFixture.CreateAsync();
        Guid existingTractor = sync.ExistingTractorId;

        await sync.RunAllAsync();
        Assert.Empty(sync.Rejections);
        EquipmentAsset[] equipment = await sync.Db.EquipmentAssets.AsNoTracking().OrderBy(x => x.Code).ToArrayAsync();
        Assert.Equal(4, equipment.Length);
        Assert.Single(equipment, x => string.Equals(x.SerialNumber, JohnDeereFixtures.TractorSerial, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(equipment, x => x.Id == existingTractor);
        Assert.Contains(equipment, x => x.SerialNumber == JohnDeereFixtures.CombineVin && x.Type == EquipmentType.Harvester);
        Assert.Contains(equipment, x => x.Name == "DB60 planter" && x.Type == EquipmentType.Implement);

        var jobs = await sync.Db.GeospatialImportJobs.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, jobs.Length);
        Assert.Equal(2, await sync.Db.GeospatialImportFeatures.CountAsync());
        Assert.Empty(await sync.Db.FarmFields.Where(x => x.Id != sync.FieldId).ToArrayAsync());

        MachineryTaskFile[] files = await sync.Db.MachineryTaskFiles.AsNoTracking().ToArrayAsync();
        Assert.Equal(4, files.Length);
        Assert.All(files, x => Assert.Equal((MachineryTaskDirection.Import, MachineryTaskFormat.IsoXml, ExchangeStatus.Received),
            (x.Direction, x.Format, x.Status)));
        MachineryTaskFile seeding = Assert.Single(files, x => x.ExternalTaskId!.StartsWith("john-deere:op-seed-1:", StringComparison.Ordinal));
        Assert.Equal(sync.FieldId, seeding.FieldId);
        Assert.Equal(existingTractor, seeding.EquipmentId);
        IsoXmlTaskData data = IsoXmlTaskDataReader.Read(sync.Storage.Objects[seeding.ObjectKey]);
        IsoXmlTask task = Assert.Single(data.Tasks);
        Assert.Equal("Seeding", IsoXmlCompletedTaskWriter.OperationType(task.Designator));
        Assert.Equal("North 40", Assert.Single(data.Partfields).Designator);
        Assert.Equal(sync.FieldId, data.Links.Values.Single());
        Assert.Contains(task.Times, x => x.Type == 4);

        Assert.Equal(2, await sync.Db.MachineryTelemetry.CountAsync());
        Assert.Equal(1234.5m, (await sync.Db.MachineryTelemetry.SingleAsync(x => x.EquipmentId == existingTractor)).EngineHours);

        var before = await sync.CountsAsync();
        await sync.RunAllAsync();
        Assert.Empty(sync.Rejections);
        Assert.Equal(before, await sync.CountsAsync());
    }

    [Fact]
    public async Task A_provider_correction_supersedes_the_staged_file_but_never_one_already_applied()
    {
        await using var sync = await SyncFixture.CreateAsync();
        await sync.RunAllAsync();
        MachineryTaskFile original = await sync.Db.MachineryTaskFiles.AsNoTracking().SingleAsync(x => x.ExternalTaskId!.StartsWith("john-deere:op-app-1:"));

        sync.Http.Routes["/platform/organizations/4321/fields/F1/fieldOperations"] = JohnDeereFixtures.F1Operations
            .Replace("\"value\":32,\"unitId\":\"gal\"", "\"value\":30,\"unitId\":\"gal\"");
        await sync.RunAsync("""{"resource":"fieldOperations"}""");
        Assert.Empty(sync.Rejections);
        sync.Db.ChangeTracker.Clear();
        MachineryTaskFile[] versions = await sync.Db.MachineryTaskFiles.Where(x => x.ExternalTaskId!.StartsWith("john-deere:op-app-1:")).ToArrayAsync();
        Assert.Equal(2, versions.Length);
        Assert.Equal(ExchangeStatus.Rejected, versions.Single(x => x.Id == original.Id).Status);
        Assert.Equal(ExchangeStatus.Received, versions.Single(x => x.Id != original.Id).Status);
        Assert.Equal(5, await sync.Db.MachineryTaskFiles.CountAsync());
    }

    [Fact]
    public async Task Telemetry_for_a_machine_that_is_not_on_the_farm_is_rejected_not_guessed()
    {
        await using var sync = await SyncFixture.CreateAsync();
        await sync.RunAsync("""{"resource":"telemetry"}""");
        Assert.Equal(["equipment_missing"], sync.Rejections.Select(x => x.Code!).Distinct().ToArray());
        Assert.Equal(1, await sync.Db.MachineryTelemetry.CountAsync());
    }

    private static ProviderFieldOperationValue[] Operations(string page, string fieldId) =>
        Values(page).Select(x => JohnDeereMapping.Operation(x, fieldId, null, JohnDeereMapping.EmbeddedMachines(x)))
            .OfType<ProviderFieldOperationValue>().ToArray();

    private static JsonElement[] Values(string page) =>
        JsonDocument.Parse(page).RootElement.GetProperty("values").EnumerateArray().ToArray();

    private sealed class Harness
    {
        public FakeDeere Http { get; } = new();
        public FakeTokens Tokens { get; } = new();
        public JohnDeereApiClient Client { get; }
        public JohnDeereMachineryAdapter Adapter { get; }
        public Guid ConnectionId => Tokens.ConnectionId;

        public Harness()
        {
            Client = new JohnDeereApiClient(new HttpClient(Http), Tokens, Options.Create(new JohnDeereOptions()), NullLogger<JohnDeereApiClient>.Instance);
            Adapter = new JohnDeereMachineryAdapter(Client);
        }

        public Task<ProviderIngestionResult> IngestAsync(string feed, string? checkpoint = null, Guid? farmId = null) =>
            Adapter.IngestAsync(new ProviderIngestionContext(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), farmId ?? Guid.NewGuid(),
                IntegrationFeedType.Machinery, IntegrationTargetType.Farm, null, JohnDeereFixtures.Organization, "{}", feed, checkpoint, null,
                null, null, Now, null, ConnectionId), CancellationToken.None);
    }

    private sealed class SyncFixture : IAsyncDisposable
    {
        public required PlatformDbContext Db { get; init; }
        public required Harness Deere { get; init; }
        public required ProviderMachineryRecorder Recorder { get; init; }
        public required FakeStorage Storage { get; init; }
        public Guid FarmId { get; init; }
        public Guid FieldId { get; init; }
        public Guid ExistingTractorId { get; init; }
        public FakeDeere Http => Deere.Http;
        public List<ProviderRecordOutcome> Rejections { get; } = [];
        private readonly Dictionary<string, string> checkpoints = [];

        public static async Task<SyncFixture> CreateAsync()
        {
            Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid();
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
            var tenant = new TestTenantContext(tenantId);
            var db = new PlatformDbContext(options, tenant);
            var field = new FarmField(Guid.NewGuid(), farmId, "North 40");
            field.TryAssignExternalReference("F1");
            db.FarmFields.Add(field);
            var tractor = new EquipmentAsset(Guid.NewGuid(), farmId, "TR-1", "Main tractor", EquipmentType.Tractor, "John Deere", "8370R",
                JohnDeereFixtures.TractorSerial.ToLowerInvariant(), 2023);
            db.EquipmentAssets.Add(tractor);
            await db.SaveChangesAsync();
            var storage = new FakeStorage();
            return new SyncFixture
            {
                Db = db, Deere = new Harness(), Storage = storage, FarmId = farmId, FieldId = field.Id, ExistingTractorId = tractor.Id,
                Recorder = new ProviderMachineryRecorder(db, storage, new GeospatialImportParser(), tenant)
            };
        }

        public async Task RunAllAsync()
        {
            checkpoints.Clear();
            foreach (string resource in new[] { "equipment", "boundaries", "fieldOperations", "telemetry" })
                await RunAsync($$"""{"resource":"{{resource}}"}""");
        }

        /// <summary>What the ingestion worker does with each record, without its ingestion-record dedupe, so the recorder's own idempotency is tested.</summary>
        public async Task RunAsync(string feed)
        {
            ProviderIngestionResult result = await Deere.IngestAsync(feed, null, FarmId);
            foreach (ProviderRecord record in result.Records)
            {
                string sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(record.PayloadJson)));
                var source = new ProviderSyncSource(Deere.ConnectionId, JohnDeereOptions.ProviderCode, Guid.NewGuid(), FarmId, Guid.NewGuid(),
                    record.ExternalRecordId, sha, record.ObservedAt);
                ProviderRecordOutcome outcome = await Recorder.RecordAsync(source, record.Normalized, Now, CancellationToken.None);
                if (!outcome.Processed) Rejections.Add(outcome);
                await Db.SaveChangesAsync();
            }
        }

        public async Task<(int Equipment, int Jobs, int Features, int Files, int Telemetry, int Links, int Fields)> CountsAsync() =>
            (await Db.EquipmentAssets.CountAsync(), await Db.GeospatialImportJobs.CountAsync(), await Db.GeospatialImportFeatures.CountAsync(),
                await Db.MachineryTaskFiles.CountAsync(), await Db.MachineryTelemetry.CountAsync(), await Db.ProviderEntityLinks.CountAsync(),
                await Db.FarmFields.CountAsync());

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    /// <summary>Serves fixtures by exact path and query first, then by path; queued one-off responses win.</summary>
    private sealed class FakeDeere : HttpMessageHandler
    {
        public Dictionary<string, string> Routes { get; } = JohnDeereFixtures.Routes();
        public List<(string Method, string Uri, string Authorization, string Accept, string Body, long BodyLength)> Requests { get; } = [];
        private readonly ConcurrentDictionary<string, Queue<Func<HttpResponseMessage>>> once = new();

        public void Once(string path, HttpStatusCode status, string body, int? retryAfterSeconds = null, string? location = null) =>
            once.GetOrAdd(path, _ => new()).Enqueue(() =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (retryAfterSeconds is { } seconds) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
                if (location is not null) response.Headers.Location = new Uri(location);
                return response;
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Uri uri = request.RequestUri!;
            Requests.Add((request.Method.Method, uri.AbsoluteUri, request.Headers.Authorization?.ToString() ?? string.Empty,
                request.Headers.Accept.ToString(), Encoding.UTF8.GetString(body), body.LongLength));
            if (once.TryGetValue(uri.AbsolutePath, out var queued) && queued.TryDequeue(out var make)) return make();
            string? content = Routes.TryGetValue(uri.PathAndQuery, out string? exact) ? exact
                : Routes.TryGetValue(uri.AbsolutePath, out string? byPath) ? byPath : null;
            if (content is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
            response.Headers.Add("X-RateLimit-Remaining", "17");
            return response;
        }
    }

    private sealed class FakeTokens : IProviderAccessTokenSource
    {
        public Guid ConnectionId { get; } = Guid.NewGuid();
        public int Refreshes { get; private set; }
        private string current = "access-1";

        public OAuthAccess Access(string token) => new(ConnectionId, JohnDeereOptions.ProviderCode, token, Now.AddHours(12),
            """{"accountId":"4321","accountName":"Murimi Estates"}""");

        public Task<OAuthAccess> GetAccessAsync(Guid connectionId, CancellationToken cancellationToken) => Task.FromResult(Access(current));

        public Task<OAuthAccess> RefreshAfterUnauthorizedAsync(Guid connectionId, string rejectedAccessToken, CancellationToken cancellationToken)
        {
            Refreshes++;
            current = $"access-{Refreshes + 1}";
            return Task.FromResult(Access(current));
        }
    }

    private sealed class FakeStorage : IMediaStorage
    {
        public Dictionary<string, byte[]> Objects { get; } = [];

        public async Task<string> PutImportAsync(Guid tenantId, Guid importId, string contentType, Stream content, long byteSize,
            CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            string key = $"imports/{tenantId:N}/{importId:N}";
            Objects[key] = copy.ToArray();
            return key;
        }

        public Task<Stream> OpenReadAsync(string objectKey, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(Objects[objectKey], writable: false));

        public Task<long> AppendChunkAsync(Guid tenantId, Guid uploadId, long expectedOffset, Stream content, long maximumChunkBytes, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<MediaInspection> InspectPendingAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Stream> OpenPendingReadAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> CommitAsync(Guid tenantId, Guid uploadId, Guid evidenceId, string contentType, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> PutExportAsync(Guid tenantId, Guid exportId, string category, string fileExtension, string contentType, Stream content, long byteSize, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> PutDerivedAsync(Guid tenantId, Guid assetId, string fileExtension, string contentType, Stream content, long byteSize, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteDerivedAsync(Guid tenantId, string objectKey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeletePendingAsync(Guid tenantId, Guid uploadId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TestTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }
}
