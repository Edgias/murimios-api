using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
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
using EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Machinery;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests.Cnh;
using EquipmentAsset = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentAsset;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;
using IntegrationTargetType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationTargetType;

/// <summary>
/// Task 21: the CNH FieldOps connector against recorded fixtures and a fake HTTP handler. Covers the OAuth
/// specifics, subscription key, mapping, pagination, token refresh, rate limiting, request budgets, ISOXML totals,
/// duplicate delivery and idempotent re-sync through the same recorder as task 20. Nothing here calls CNH.
/// </summary>
public sealed class CnhConnectorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Authorisation_names_the_audience_and_connection_and_tokens_take_credentials_in_the_body()
    {
        var options = new CnhOptions();
        options.OAuth.ClientId = "client";
        options.OAuth.ClientSecret = "secret";
        options.OAuth.RedirectUri = "https://app.example/oauth/callback";
        var profile = new CnhOAuthProfile(new OAuthTokenEndpointClient(new HttpClient(), TimeProvider.System), Options.Create(options));
        string query = Uri.UnescapeDataString(profile.BuildAuthorizationUri("st", "challenge").Query);
        Assert.StartsWith("https://stg.identity.cnhind.com/authorize?", profile.BuildAuthorizationUri("st", "challenge").AbsoluteUri);
        Assert.Contains("audience=https://sandbox.api-data.cnh.com/", query);
        Assert.Contains("connection=STG-ADFS-CONN", query);
        Assert.Contains("scope=offline_access", query);
        Assert.Equal(OAuthClientAuthentication.RequestBody, options.OAuth.ClientAuthentication);
        Assert.Equal(CnhOptions.ProviderCode, profile.ProviderCode);
    }

    [Fact]
    public void Equipment_maps_vin_brand_and_type()
    {
        JsonElement[] items = JsonDocument.Parse(CnhFixtures.Equipment).RootElement.GetProperty("equipment").EnumerateArray().ToArray();
        ProviderEquipmentValue tractor = CnhMapping.Equipment(items[0])!;
        Assert.Equal((CnhFixtures.TractorVin, "Magnum 380", "Case IH", "Magnum 380 Rowtrac", CnhFixtures.TractorVin, EquipmentType.Tractor, "CNH-4KXKBE641036"),
            (tractor.ExternalId, tractor.Name, tractor.Manufacturer, tractor.Model, tractor.SerialNumber, tractor.Type, tractor.SuggestedCode));
        ProviderEquipmentValue combine = CnhMapping.Equipment(items[1])!;
        Assert.Equal(("New Holland", EquipmentType.Harvester), (combine.Manufacturer, combine.Type));
    }

    [Fact]
    public void Boundaries_combine_outer_and_inner_into_a_closed_multipolygon_with_a_hole_and_net_area()
    {
        JsonElement[] details = [Parse(CnhFixtures.B1), Parse(CnhFixtures.B2)];
        ProviderFieldBoundary boundary = CnhMapping.Boundary("FLD1", "North 40", details)!;
        Assert.Equal(("B1", "FLD1", "North 40", 18m), (boundary.ExternalBoundaryId, boundary.ExternalFieldId, boundary.FieldName, boundary.AreaHectares!.Value));
        Assert.Equal(new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), boundary.ModifiedAt);
        using JsonDocument geometry = JsonDocument.Parse(boundary.GeoJsonGeometry);
        Assert.Equal("MultiPolygon", geometry.RootElement.GetProperty("type").GetString());
        JsonElement polygon = Assert.Single(geometry.RootElement.GetProperty("coordinates").EnumerateArray());
        Assert.Equal(2, polygon.GetArrayLength());
        JsonElement shell = polygon[0];
        Assert.Equal(5, shell.GetArrayLength());
        Assert.Equal((31.0, -17.8), (shell[0][0].GetDouble(), shell[0][1].GetDouble()));
        Assert.Equal(shell[0].GetRawText(), shell[4].GetRawText());

        Assert.Null(CnhMapping.Boundary("FLD1", "North 40", [Parse(CnhFixtures.B2)]));
    }

    [Theory]
    [InlineData("Planting", "Seeding")]
    [InlineData("Seeding", "Seeding")]
    [InlineData("Spraying", "Application")]
    [InlineData("Fertilizing", "Application")]
    [InlineData("Harvest", "Harvest")]
    [InlineData("Tillage", "Tillage")]
    [InlineData("Transport", null)]
    public void Operation_types_map_to_the_staged_types(string cnh, string? staged) => Assert.Equal(staged, CnhMapping.OperationType(cnh));

    [Fact]
    public void Isoxml_operation_files_give_area_totals_and_rates_in_canonical_units()
    {
        var totals = Integrations.Machinery.IsoXmlOperationSummary.Summarise(CnhFixtures.SprayingTaskData(), false);
        Assert.Equal(18m, totals.AreaHectares);
        ProviderOperationProduct product = Assert.Single(totals.Products);
        Assert.Equal(("Liberty 280", 540m, 30m, "L", false), (product.Name, product.TotalQuantity!.Value, product.RatePerHectare!.Value, product.Unit, product.IsOutput));
        Assert.Empty(totals.Warnings);
    }

    [Fact]
    public async Task Operations_follow_pagination_read_isoxml_files_and_keep_cn1_operations_without_totals()
    {
        var harness = new Harness();
        ProviderIngestionResult result = await harness.IngestAsync("""{"resource":"fieldOperations"}""");
        Assert.Equal(["operation:op-spray-1", "operation:op-plant-1", "operation:op-harvest-1"], result.Records.Select(x => x.ExternalRecordId).ToArray());
        var spray = (ProviderFieldOperationValue)result.Records[0].Normalized;
        Assert.Equal(("Application", "FLD1", 18m, "Maize"), (spray.OperationType, spray.ExternalFieldId, spray.AreaHectares!.Value, spray.CropName));
        Assert.Equal(540m, Assert.Single(spray.Products).TotalQuantity);
        Assert.Equal(CnhFixtures.TractorVin, Assert.Single(spray.Machines).ExternalId);
        var plant = (ProviderFieldOperationValue)result.Records[1].Normalized;
        Assert.Equal("Seeding", plant.OperationType);
        Assert.Empty(plant.Products);
        Assert.Contains(plant.Warnings, x => x.Contains("CN1", StringComparison.Ordinal));
        var harvest = (ProviderFieldOperationValue)result.Records[2].Normalized;
        Assert.Contains(harvest.Warnings, x => x.Contains("2 fields", StringComparison.Ordinal));
        Assert.Equal("2026-11-23T12:00:00Z", JsonDocument.Parse(result.CheckpointJson!).RootElement.GetProperty("since").GetString());
        Assert.Contains(harness.Http.Requests, x => x.Uri.Contains("startDate=2026-11-13T12%3A00%3A00Z", StringComparison.Ordinal));
        Assert.All(harness.Http.Requests, x => Assert.Equal("test-key", x.SubscriptionKey));
        Assert.Single(harness.Http.Requests, x => x.Uri.EndsWith("/download", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_operations_budget_stop_keeps_the_page_and_resumes_there()
    {
        var harness = new Harness();
        ProviderIngestionResult partial = await harness.IngestAsync("""{"resource":"fieldOperations","maxRequests":1}""");
        Assert.Empty(partial.Records);
        JsonElement stopped = JsonDocument.Parse(partial.CheckpointJson!).RootElement;
        Assert.Equal((1, "2026-11-16T12:00:00Z"), (stopped.GetProperty("page").GetInt32(), stopped.GetProperty("since").GetString()));

        // Page 1 and its file download fit in two requests; the third (page 2) is over budget.
        ProviderIngestionResult two = await harness.IngestAsync("""{"resource":"fieldOperations","maxRequests":2}""", partial.CheckpointJson);
        Assert.Equal(["operation:op-spray-1", "operation:op-plant-1"], two.Records.Select(x => x.ExternalRecordId).ToArray());
        Assert.Equal(2, JsonDocument.Parse(two.CheckpointJson!).RootElement.GetProperty("page").GetInt32());
        ProviderIngestionResult rest = await harness.IngestAsync("""{"resource":"fieldOperations"}""", two.CheckpointJson);
        Assert.Equal(["operation:op-harvest-1"], rest.Records.Select(x => x.ExternalRecordId).ToArray());
    }

    [Fact]
    public async Task Boundaries_walk_growers_farms_and_fields_and_resume_at_the_field_when_the_budget_runs_out()
    {
        var harness = new Harness();
        ProviderIngestionResult first = await harness.IngestAsync("""{"resource":"boundaries","maxRequests":6}""");
        ProviderFieldBoundary north = Assert.IsType<ProviderFieldBoundarySetValue>(Assert.Single(first.Records).Normalized).Boundaries[0];
        Assert.Equal("FLD1", north.ExternalFieldId);
        JsonElement stopped = JsonDocument.Parse(first.CheckpointJson!).RootElement;
        Assert.Equal((0, 0, 1), (stopped.GetProperty("growerIndex").GetInt32(), stopped.GetProperty("farmIndex").GetInt32(), stopped.GetProperty("fieldIndex").GetInt32()));

        ProviderIngestionResult second = await harness.IngestAsync("""{"resource":"boundaries"}""", first.CheckpointJson);
        ProviderFieldBoundary river = Assert.IsType<ProviderFieldBoundarySetValue>(Assert.Single(second.Records).Normalized).Boundaries[0];
        Assert.Equal(("FLD2", "River", 15m), (river.ExternalFieldId, river.FieldName, river.AreaHectares!.Value));
        Assert.Equal(0, JsonDocument.Parse(second.CheckpointJson!).RootElement.GetProperty("fieldIndex").GetInt32());
    }

    [Fact]
    public async Task Telemetry_reads_the_iso15143_xml_fleet_pages_through_the_shared_mapper()
    {
        var harness = new Harness();
        ProviderIngestionResult result = await harness.IngestAsync("""{"resource":"telemetry"}""");
        Assert.Equal([$"aemp:{CnhFixtures.TractorVin}:20261216T100000Z", $"aemp:{CnhFixtures.CombineVin}:20261216T080000Z"],
            result.Records.Select(x => x.ExternalRecordId).ToArray());
        var tractor = (ProviderMachineTelemetryValue)result.Records[0].Normalized;
        Assert.Equal((CnhFixtures.TractorVin, 405.3m, 56.3m, -17.795), (tractor.ExternalEquipmentId, tractor.EngineHours!.Value, tractor.FuelLevelPercent!.Value, tractor.Latitude!.Value));
        Assert.Equal(["/v1/Fleet/1", "/v1/Fleet/2"], harness.Http.Requests.Select(x => new Uri(x.Uri).AbsolutePath).ToArray());
        Assert.StartsWith("application/xml", harness.Http.Requests[0].Accept);
    }

    [Fact]
    public async Task A_401_refreshes_once_a_short_429_waits_and_403_is_not_retried()
    {
        var harness = new Harness();
        harness.Http.Once("/v1/equipment", HttpStatusCode.Unauthorized);
        ProviderIngestionResult result = await harness.IngestAsync("""{"resource":"equipment"}""");
        Assert.Equal([$"equipment:{CnhFixtures.TractorVin}", $"equipment:{CnhFixtures.CombineVin}"], result.Records.Select(x => x.ExternalRecordId).ToArray());
        Assert.Equal(1, harness.Tokens.Refreshes);
        Assert.Equal(["Bearer access-1", "Bearer access-2"], harness.Http.Requests.Select(x => x.Authorization).ToArray());

        harness.Http.Once("/v1/equipment", HttpStatusCode.TooManyRequests, retryAfterSeconds: 0);
        Assert.Equal(2, (await harness.IngestAsync("""{"resource":"equipment"}""")).Records.Count);
        harness.Http.Once("/v1/equipment", HttpStatusCode.TooManyRequests, retryAfterSeconds: 60);
        var throttled = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal(("cnh_rate_limited", true, 429), (throttled.Code, throttled.Retriable, throttled.HttpStatusCode));
        harness.Http.Once("/v1/equipment", HttpStatusCode.Forbidden);
        var forbidden = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal(("cnh_access_denied", false), (forbidden.Code, forbidden.Retriable));
        harness.Http.Once("/v1/equipment", HttpStatusCode.ServiceUnavailable);
        Assert.True((await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"equipment"}"""))).Retriable);
    }

    [Fact]
    public async Task Links_off_cnh_hosts_are_refused_and_a_missing_subscription_key_stops_before_any_call()
    {
        var harness = new Harness();
        harness.Http.Routes["/v1/Fleet/1"] = CnhFixtures.FleetPage1.Replace(CnhFixtures.FleetPage2Url, "https://attacker.example/steal");
        var refused = await Assert.ThrowsAsync<ProviderAdapterException>(() => harness.IngestAsync("""{"resource":"telemetry"}"""));
        Assert.Equal("cnh_link_untrusted", refused.Code);
        Assert.DoesNotContain(harness.Http.Requests, x => x.Uri.Contains("attacker", StringComparison.Ordinal));

        var keyless = new Harness(subscriptionKey: "");
        var missing = await Assert.ThrowsAsync<ProviderAdapterException>(() => keyless.IngestAsync("""{"resource":"equipment"}"""));
        Assert.Equal(("cnh_subscription_key_missing", false), (missing.Code, missing.Retriable));
        Assert.Empty(keyless.Http.Requests);
    }

    [Fact]
    public async Task Companies_are_listed_as_accounts()
    {
        var harness = new Harness();
        IReadOnlyList<ProviderAccount> accounts = await new CnhAccountDirectory(harness.Client)
            .ListAccountsAsync(harness.Tokens.Access("access-1"), CancellationToken.None);
        Assert.Equal([("ACC000001111", "Murimi Estates", true), ("ACC000002222", "Neighbour Farms", true)],
            accounts.Select(x => (x.Id, x.Name, x.IsConnected)).ToArray());
    }

    [Fact]
    public async Task Work_order_push_uploads_the_isoxml_archive_to_the_company_files()
    {
        var harness = new Harness();
        harness.Http.Once($"/v1/companies/{CnhFixtures.Company}/files", HttpStatusCode.Created, """{"fileId":"9f1c"}""");
        ProviderFileDelivery delivery = await new CnhTaskFileTransfer(harness.Client)
            .SendAsync(harness.Tokens.Access("access-1"), "Spray / North 40 (work order).zip", [1, 2, 3], CancellationToken.None);
        Assert.Equal(("9f1c", $"{CnhFixtures.Api}/companies/{CnhFixtures.Company}/files/9f1c"), (delivery.ExternalFileId, delivery.Location));
        var request = Assert.Single(harness.Http.Requests);
        Assert.Equal("POST", request.Method);
        Assert.Contains("name=fileType", request.Body);
        Assert.Contains("ISOXML", request.Body);
        Assert.Contains("filename=\"Spray  North 40 work order.zip\"", request.Body);
    }

    [Fact]
    public async Task One_sync_creates_equipment_boundary_previews_staged_operations_and_telemetry_and_a_second_sync_creates_nothing()
    {
        await using var sync = await SyncFixture.CreateAsync();
        await sync.RunAllAsync();
        Assert.Empty(sync.Rejections);

        EquipmentAsset[] equipment = await sync.Db.EquipmentAssets.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, equipment.Length);
        Assert.Contains(equipment, x => x.Id == sync.ExistingTractorId);
        Assert.Contains(equipment, x => x.SerialNumber == CnhFixtures.CombineVin && x.Type == EquipmentType.Harvester && x.Manufacturer == "New Holland");
        Assert.DoesNotContain(equipment, x => x.SerialNumber == CnhFixtures.OtherCompanyVin);

        Assert.Equal(2, await sync.Db.GeospatialImportJobs.CountAsync());
        Assert.Equal(2, await sync.Db.GeospatialImportFeatures.CountAsync());

        MachineryTaskFile[] files = await sync.Db.MachineryTaskFiles.AsNoTracking().ToArrayAsync();
        Assert.Equal(3, files.Length);
        Assert.All(files, x => Assert.Equal((MachineryTaskDirection.Import, MachineryTaskFormat.IsoXml, ExchangeStatus.Received), (x.Direction, x.Format, x.Status)));
        MachineryTaskFile spray = Assert.Single(files, x => x.ExternalTaskId!.StartsWith("cnh-fieldops:op-spray-1:", StringComparison.Ordinal));
        Assert.Equal((sync.FieldId, sync.ExistingTractorId), (spray.FieldId, spray.EquipmentId));
        IsoXmlTaskData staged = IsoXmlTaskDataReader.Read(sync.Storage.Objects[spray.ObjectKey]);
        IsoXmlTask task = Assert.Single(staged.Tasks);
        Assert.Equal("Application", IsoXmlCompletedTaskWriter.OperationType(task.Designator));
        Assert.Contains(task.Times.SelectMany(x => x.Values), x => x.Ddi == IsoXmlDdi.TotalVolume && x.Value == 540);

        Assert.Equal(2, await sync.Db.MachineryTelemetry.CountAsync());
        Assert.Equal(405.3m, (await sync.Db.MachineryTelemetry.SingleAsync(x => x.EquipmentId == sync.ExistingTractorId)).EngineHours);

        var before = await sync.CountsAsync();
        await sync.RunAllAsync();
        Assert.Empty(sync.Rejections);
        Assert.Equal(before, await sync.CountsAsync());
    }

    [Fact]
    public async Task Telemetry_for_a_machine_that_is_not_on_the_farm_is_rejected_not_guessed()
    {
        await using var sync = await SyncFixture.CreateAsync();
        sync.Http.Routes["/v1/Fleet/1"] = CnhFixtures.UnknownMachineFleetPage;
        await sync.RunAsync("""{"resource":"telemetry"}""");
        Assert.Equal(["equipment_missing"], sync.Rejections.Select(x => x.Code!).Distinct().ToArray());
        Assert.Equal(0, await sync.Db.MachineryTelemetry.CountAsync());
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private sealed class Harness
    {
        public FakeCnh Http { get; } = new();
        public FakeTokens Tokens { get; } = new();
        public CnhApiClient Client { get; }
        public CnhMachineryAdapter Adapter { get; }
        public Guid ConnectionId => Tokens.ConnectionId;

        public Harness(string subscriptionKey = "test-key")
        {
            Client = new CnhApiClient(new HttpClient(Http), Tokens, Options.Create(new CnhOptions { SubscriptionKey = subscriptionKey }),
                NullLogger<CnhApiClient>.Instance);
            Adapter = new CnhMachineryAdapter(Client);
        }

        public Task<ProviderIngestionResult> IngestAsync(string feed, string? checkpoint = null, Guid? farmId = null) =>
            Adapter.IngestAsync(new ProviderIngestionContext(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), farmId ?? Guid.NewGuid(),
                IntegrationFeedType.Machinery, IntegrationTargetType.Farm, null, CnhFixtures.Company, "{}", feed, checkpoint, null,
                null, null, Now, null, ConnectionId), CancellationToken.None);
    }

    private sealed class SyncFixture : IAsyncDisposable
    {
        public required PlatformDbContext Db { get; init; }
        public required Harness Cnh { get; init; }
        public required ProviderMachineryRecorder Recorder { get; init; }
        public required FakeStorage Storage { get; init; }
        public Guid FarmId { get; init; }
        public Guid FieldId { get; init; }
        public Guid ExistingTractorId { get; init; }
        public FakeCnh Http => Cnh.Http;
        public List<ProviderRecordOutcome> Rejections { get; } = [];

        public static async Task<SyncFixture> CreateAsync()
        {
            Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid();
            var options = new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
            var tenant = new TestTenantContext(tenantId);
            var db = new PlatformDbContext(options, tenant);
            var field = new FarmField(Guid.NewGuid(), farmId, "North 40");
            field.TryAssignExternalReference("FLD1");
            db.FarmFields.Add(field);
            var tractor = new EquipmentAsset(Guid.NewGuid(), farmId, "TR-1", "Main tractor", EquipmentType.Tractor, "Case IH", "Magnum 380",
                CnhFixtures.TractorVin.ToLowerInvariant(), 2024);
            db.EquipmentAssets.Add(tractor);
            await db.SaveChangesAsync();
            var storage = new FakeStorage();
            return new SyncFixture
            {
                Db = db, Cnh = new Harness(), Storage = storage, FarmId = farmId, FieldId = field.Id, ExistingTractorId = tractor.Id,
                Recorder = new ProviderMachineryRecorder(db, storage, new GeospatialImportParser(), tenant)
            };
        }

        public async Task RunAllAsync()
        {
            foreach (string resource in new[] { "equipment", "boundaries", "fieldOperations", "telemetry" })
                await RunAsync($$"""{"resource":"{{resource}}"}""");
        }

        /// <summary>What the ingestion worker does with each record, without its ingestion-record dedupe, so the recorder's own idempotency is tested.</summary>
        public async Task RunAsync(string feed)
        {
            ProviderIngestionResult result = await Cnh.IngestAsync(feed, null, FarmId);
            foreach (ProviderRecord record in result.Records)
            {
                string sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(record.PayloadJson)));
                var source = new ProviderSyncSource(Cnh.ConnectionId, CnhOptions.ProviderCode, Guid.NewGuid(), FarmId, Guid.NewGuid(),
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

    /// <summary>Serves fixtures by path, or by path and page number; queued one-off responses win.</summary>
    private sealed class FakeCnh : HttpMessageHandler
    {
        public Dictionary<string, string> Routes { get; } = CnhFixtures.Routes();
        public Dictionary<string, byte[]> Files { get; } = CnhFixtures.Files();
        public List<(string Method, string Uri, string Authorization, string Accept, string SubscriptionKey, string Body)> Requests { get; } = [];
        private readonly ConcurrentDictionary<string, Queue<Func<HttpResponseMessage>>> once = new();

        public void Once(string path, HttpStatusCode status, string body = "{}", int? retryAfterSeconds = null) =>
            once.GetOrAdd(path, _ => new()).Enqueue(() =>
            {
                var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
                if (retryAfterSeconds is { } seconds) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
                return response;
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Uri uri = request.RequestUri!;
            Requests.Add((request.Method.Method, uri.AbsoluteUri, request.Headers.Authorization?.ToString() ?? string.Empty, request.Headers.Accept.ToString(),
                request.Headers.TryGetValues(CnhApiClient.SubscriptionKeyHeader, out var key) ? key.Single() : string.Empty, body));
            if (once.TryGetValue(uri.AbsolutePath, out var queued) && queued.TryDequeue(out var make)) return make();
            if (Files.TryGetValue(uri.AbsolutePath, out byte[]? bytes))
            {
                var file = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                file.Content.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
                return file;
            }
            string? page = System.Web.HttpUtility.ParseQueryString(uri.Query)["pageNumber"];
            string? content = page is not null && Routes.TryGetValue($"{uri.AbsolutePath}?pageNumber={page}", out string? paged) ? paged
                : Routes.TryGetValue(uri.AbsolutePath, out string? byPath) ? byPath : null;
            if (content is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
            string mediaType = content.TrimStart().StartsWith('<') ? "application/xml" : "application/json";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, mediaType) };
        }
    }

    private sealed class FakeTokens : IProviderAccessTokenSource
    {
        public Guid ConnectionId { get; } = Guid.NewGuid();
        public int Refreshes { get; private set; }
        private string current = "access-1";

        public OAuthAccess Access(string token) => new(ConnectionId, CnhOptions.ProviderCode, token, Now.AddHours(1),
            """{"accountId":"ACC000001111","accountName":"Murimi Estates"}""");

        public Task<OAuthAccess> GetAccessAsync(Guid connectionId, CancellationToken cancellationToken) => Task.FromResult(Access(current));

        public Task<OAuthAccess> RefreshAfterUnauthorizedAsync(Guid connectionId, string rejectedAccessToken, CancellationToken cancellationToken)
        {
            Refreshes++;
            current = $"access-{Refreshes + 1}";
            return Task.FromResult(Access(current));
        }
    }
}
