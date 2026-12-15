using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Compliance;
using EdgIQ.MurimiOS.Application.Common.Results;
using EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;
using EdgIQ.MurimiOS.Application.Traceability.ExportFsma204Spreadsheet;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.Infrastructure.IntegrationTests;
using ComplianceAssessment = global::EdgIQ.MurimiOS.Domain.ComplianceAssessment.ComplianceAssessment;
using ComplianceControlApplicability = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceControlApplicability;
using ComplianceControlPoint = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceControlPoint;
using ComplianceEvaluationResult = global::EdgIQ.MurimiOS.Domain.ComplianceAssessment.ComplianceEvaluationResult;
using ComplianceStandardStatus = global::EdgIQ.MurimiOS.Domain.ComplianceStandardVersion.ComplianceStandardStatus;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using Delivery = global::EdgIQ.MurimiOS.Domain.Delivery.Delivery;
using DeliveryLine = global::EdgIQ.MurimiOS.Domain.Delivery.DeliveryLine;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using InfrastructureAssetStatus = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.InfrastructureAssetStatus;
using InfrastructureAssetType = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.InfrastructureAssetType;
using ITenantContext = global::EdgIQ.MurimiOS.Application.Common.Abstractions.ITenantContext;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using SiteInfrastructureAsset = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.SiteInfrastructureAsset;
using StorageLot = global::EdgIQ.MurimiOS.Domain.StorageLot.StorageLot;
using TenantRole = global::EdgIQ.MurimiOS.Domain.TenantMembership.TenantRole;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;
using TraceEventObject = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventObject;
using TraceEventType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventType;
using TraceLink = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceLink;
using TraceObjectRole = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectRole;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TraceRelationshipType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceRelationshipType;

public sealed class Fsma204TraceabilityTests
{
    private static readonly DateTimeOffset Harvested = DateTimeOffset.Parse("2026-06-01T07:00:00Z");
    private static readonly DateTimeOffset Packed = DateTimeOffset.Parse("2026-06-01T15:00:00Z");
    private static readonly DateTimeOffset Shipped = DateTimeOffset.Parse("2026-06-02T09:00:00Z");
    private static readonly DateTimeOffset Received = DateTimeOffset.Parse("2026-06-03T06:00:00Z");
    private static readonly DateTimeOffset Repacked = DateTimeOffset.Parse("2026-06-02T12:00:00Z");

    private static readonly string[] Evaluators =
    [
        "fsma204.harvesting.kdes", "fsma204.initial_packing.kdes", "fsma204.shipping.kdes",
        "fsma204.receiving.kdes", "fsma204.transformation.kdes", "fsma204.lot_codes"
    ];

    [Fact]
    public async Task Fsma_204_pack_installs_and_names_its_rule_version()
    {
        var catalog = new ComplianceStandardPackCatalog();
        ComplianceStandardPack pack = catalog.Find("fda-fsma-204-food-traceability-2022")!;
        Assert.Equal("US", pack.Jurisdiction);
        Assert.Contains("not an official standard text", pack.Notice);
        Assert.Contains("20 July 2028", pack.Notice);
        Assert.Equal(100, pack.Controls.Sum(x => x.Weight));
        Assert.All(Evaluators, key => Assert.Contains(pack.Controls, x => x.EvaluatorKey == key));
        // CTE controls return NotApplicable when a farm has no such events, so they must not block submission.
        Assert.All(pack.Controls.Where(x => x.EvaluatorKey.StartsWith("fsma204.", StringComparison.Ordinal)),
            x => Assert.Equal(ComplianceControlApplicability.Conditional, x.Applicability));

        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        var installer = new ComplianceStandardPackInstaller(db, new Tenant(tenantId));
        var first = await installer.InstallAsync(pack, "test", Harvested, default);
        await db.SaveChangesAsync();
        var second = await installer.InstallAsync(pack, "test", Harvested, default);
        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(ComplianceStandardStatus.Published, first.Standard.Status);
        Assert.Equal(pack.Controls.Count, await db.ComplianceControlPoints.CountAsync());
    }

    [Fact]
    public void Harmonized_gap_pack_uses_only_existing_evaluators()
    {
        ComplianceStandardPack pack = new ComplianceStandardPackCatalog().Find("usda-harmonized-gap-v3-1")!;
        string[] existing = ["farm.fields.boundaries", "crop.operations.records", "inputs.traceability", "harvest.traceability",
            "evidence.minimum", "corrective.actions.controlled"];
        Assert.All(pack.Controls, x => Assert.Contains(x.EvaluatorKey, existing));
        Assert.Equal(100, pack.Controls.Sum(x => x.Weight));
    }

    [Fact]
    public void Key_data_elements_are_spreadsheet_columns_and_never_both_required_and_off_system()
    {
        foreach (Fsma204CriticalTrackingEvent cte in Enum.GetValues<Fsma204CriticalTrackingEvent>())
        {
            Assert.All(Fsma204KeyDataElements.Required(cte), x => Assert.Contains(x, Fsma204Columns.All));
            Assert.All(Fsma204KeyDataElements.OffSystem(cte), x => Assert.Contains(x, Fsma204Columns.All));
            Assert.Empty(Fsma204KeyDataElements.Required(cte).Intersect(Fsma204KeyDataElements.OffSystem(cte)));
        }
        Assert.Equal(Fsma204Columns.All.Count, Fsma204Columns.All.Distinct().Count());
    }

    [Fact]
    public async Task Complete_lot_passes_every_fsma_204_evaluator()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Seed seed = await SeedAsync(db, packingReference: "PACK-0601", repackReference: "REPACK-0602");

        foreach (string key in Evaluators)
        {
            AutomatedComplianceResult result = await EvaluateAsync(db, seed.FarmId, key);
            Assert.True(result.Result == ComplianceEvaluationResult.Conformant, $"{key}: {result.Notes}");
            Assert.Equal(100, result.ScorePercent);
        }

        Fsma204Record[] records = (await new Fsma204RecordBuilder(db).BuildAsync([seed.FarmId], null, null, default)).ToArray();
        Assert.Equal(
            [Fsma204CriticalTrackingEvent.Harvesting, Fsma204CriticalTrackingEvent.InitialPacking, Fsma204CriticalTrackingEvent.Shipping,
             Fsma204CriticalTrackingEvent.Transformation, Fsma204CriticalTrackingEvent.Receiving],
            records.Select(x => x.Event).ToArray());
        Fsma204Record harvest = records[0];
        Assert.Equal("Lettuce", harvest[Fsma204Columns.Commodity]);
        Assert.Equal("Romaine", harvest[Fsma204Columns.Variety]);
        Assert.Equal("North Block", harvest[Fsma204Columns.FieldName]);
        Assert.Equal("06/01/2026", harvest[Fsma204Columns.HarvestDate]);
        Assert.Equal("Green Acres - Packhouse", harvest[Fsma204Columns.RecipientBusinessName]);
        Fsma204Record packing = records[1];
        Assert.Equal("TLC-0601-A", packing[Fsma204Columns.TraceabilityLotCode]);
        Assert.Equal("H-0601", packing[Fsma204Columns.InputTraceabilityLotCode]);
        Assert.Equal("Green Acres - Packhouse", packing[Fsma204Columns.TlcSourceBusinessName]);
        Assert.Equal("36.700000, -119.800000", packing[Fsma204Columns.TlcSourceAddress]);
        Fsma204Record shipping = records[2];
        Assert.Equal("Fresh Foods DC", shipping[Fsma204Columns.RecipientBusinessName]);
        Assert.Equal("DN-100", shipping[Fsma204Columns.ReferenceDocumentNumber]);
        Assert.Equal("BOL-77", shipping[Fsma204Columns.ReferenceDocumentNumber2]);
        Assert.Equal("Green Acres - Packhouse", shipping[Fsma204Columns.TlcSourceBusinessName]);
    }

    [Fact]
    public async Task Missing_reference_documents_are_reported_per_event_and_become_findings_input()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Seed seed = await SeedAsync(db, packingReference: null, repackReference: null);

        AutomatedComplianceResult packing = await EvaluateAsync(db, seed.FarmId, "fsma204.initial_packing.kdes");
        Assert.Equal(ComplianceEvaluationResult.NonConformant, packing.Result);
        Assert.Equal(0, packing.ScorePercent);
        Assert.Contains("TLC-0601-A", packing.Notes);
        Assert.Contains(Fsma204Columns.ReferenceDocumentType, packing.Notes);
        Assert.Contains(Fsma204Columns.ReferenceDocumentNumber, packing.Notes);

        AutomatedComplianceResult harvesting = await EvaluateAsync(db, seed.FarmId, "fsma204.harvesting.kdes");
        Assert.Equal(ComplianceEvaluationResult.NonConformant, harvesting.Result);
        Assert.Contains("H-0601", harvesting.Notes);
        using JsonDocument snapshot = JsonDocument.Parse(harvesting.EvidenceSnapshotJson);
        string[] missing = snapshot.RootElement.GetProperty("missing")[0].GetProperty("elements").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal([Fsma204Columns.ReferenceDocumentType, Fsma204Columns.ReferenceDocumentNumber], missing);

        AutomatedComplianceResult transformation = await EvaluateAsync(db, seed.FarmId, "fsma204.transformation.kdes");
        Assert.Equal(ComplianceEvaluationResult.NonConformant, transformation.Result);
        Assert.Contains("TLC-0602-B", transformation.Notes);

        // Shipping and receiving draw their reference document from the delivery number, which is always present.
        Assert.Equal(ComplianceEvaluationResult.Conformant, (await EvaluateAsync(db, seed.FarmId, "fsma204.shipping.kdes")).Result);
        Assert.Equal(ComplianceEvaluationResult.Conformant, (await EvaluateAsync(db, seed.FarmId, "fsma204.receiving.kdes")).Result);
    }

    [Fact]
    public async Task Each_missing_required_element_is_reported_by_name()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Seed seed = await SeedAsync(db, packingReference: "PACK-0601", repackReference: "REPACK-0602");
        Fsma204Record[] complete = (await new Fsma204RecordBuilder(db).BuildAsync([seed.FarmId], null, null, default)).ToArray();
        foreach (Fsma204Record record in complete)
        {
            Assert.Empty(record.MissingElements);
            foreach (string column in Fsma204KeyDataElements.Required(record.Event))
                Assert.False(string.IsNullOrWhiteSpace(record[column]), $"{record.Event} {column}");
        }
    }

    [Fact]
    public async Task Farm_without_events_is_not_applicable_rather_than_failing()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Guid farmId = Guid.NewGuid();
        db.Farms.Add(new Farm(farmId, Guid.NewGuid(), "Empty", "E1", "US", "UTC"));
        await db.SaveChangesAsync();
        foreach (string key in Evaluators)
            Assert.Equal(ComplianceEvaluationResult.NotApplicable, (await EvaluateAsync(db, farmId, key)).Result);
    }

    [Fact]
    public async Task Lot_code_shared_with_a_harvest_lot_is_reported()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Seed seed = await SeedAsync(db, packingReference: "PACK-0601", repackReference: "REPACK-0602");
        db.HarvestLots.Add(new HarvestLot(Guid.NewGuid(), seed.CropZoneId, "TLC-0601-A", 10, "kg", Harvested, Guid.NewGuid(), null));
        await db.SaveChangesAsync();

        AutomatedComplianceResult result = await EvaluateAsync(db, seed.FarmId, "fsma204.lot_codes");
        Assert.Equal(ComplianceEvaluationResult.NonConformant, result.Result);
        Assert.Contains("TLC-0601-A", result.Notes);
    }

    [Fact]
    public async Task Assessment_scope_limits_the_evaluated_window()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        Seed seed = await SeedAsync(db, packingReference: null, repackReference: null);
        string scope = JsonSerializer.Serialize(new { fsma204From = "2026-07-01", fsma204To = "2026-07-31" });
        AutomatedComplianceResult result = await EvaluateAsync(db, seed.FarmId, "fsma204.initial_packing.kdes", scope);
        Assert.Equal(ComplianceEvaluationResult.NotApplicable, result.Result);
    }

    [Fact]
    public async Task Export_writes_the_sortable_spreadsheet_for_one_product_and_audits_it()
    {
        Guid tenantId = Guid.NewGuid();
        await using PlatformDbContext db = Database(tenantId);
        Seed seed = await SeedAsync(db, packingReference: "PACK-0601", repackReference: "REPACK-0602");
        await SeedOtherProductAsync(db, seed);
        var handler = new ExportFsma204SpreadsheetHandler(db, new Scope(seed.FarmId), new Tenant(tenantId), new Actor(),
            new UseCaseContext(new User(), new Metadata()), TimeProvider.System);

        UseCaseResult result = await handler.Handle(new ExportFsma204SpreadsheetQuery("lettuce", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 2), null), default);

        var file = Assert.IsType<ContentResult>(result);
        Assert.Equal("text/csv; charset=utf-8", file.ContentType);
        Assert.Equal("fsma204-lettuce-20260601-20260602.csv", file.FileName);
        byte[] bytes = Assert.IsType<byte[]>(file.Content);
        string[] lines = Encoding.UTF8.GetString(bytes).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(string.Join(',', Fsma204Columns.All), lines[0]);
        // Columns the FDA template uses on its shipping, receiving and transformation tabs.
        foreach (string column in new[] { "Traceability Lot Code", "Quantity", "Unit of Measure", "Product Description - Product Name",
                     "Product Description - Packaging Size", "Product Description - Packaging Style",
                     "Traceability Lot Code Source - Business Name", "Reference Document Type", "Reference Document Number" })
            Assert.Contains(column, Fsma204Columns.All);
        // Receipt on 3 June is outside the range and carrots are another product.
        Assert.Equal(5, lines.Length);
        Assert.Equal(["Harvesting", "Initial Packing", "Shipping", "Transformation"], lines.Skip(1).Select(x => x.Split(',')[0]).ToArray());
        Assert.DoesNotContain(lines, x => x.Contains("Carrot", StringComparison.Ordinal));

        var audit = await db.AuditEvents.SingleAsync();
        Assert.Equal("Fsma204SortableSpreadsheet", audit.EntityType);
        Assert.Equal("Exported", audit.Action);
        using JsonDocument payload = JsonDocument.Parse(audit.Changes);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), payload.RootElement.GetProperty("sha256").GetString());
        Assert.Equal(4, payload.RootElement.GetProperty("rows").GetInt32());
        Assert.Single(await db.OutboxMessages.Where(x => x.Type == "Traceability.Fsma204SpreadsheetExported").ToArrayAsync());
    }

    [Theory]
    [InlineData(null, "2026-06-01", "2026-06-02", "product_required")]
    [InlineData("Lettuce", null, "2026-06-02", "date_range_required")]
    [InlineData("Lettuce", "2026-06-03", "2026-06-02", "date_range_invalid")]
    [InlineData("Lettuce", "2024-01-01", "2026-06-02", "date_range_too_long")]
    public async Task Export_rejects_incomplete_requests(string? product, string? from, string? to, string code)
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        var handler = new ExportFsma204SpreadsheetHandler(db, new Scope(Guid.NewGuid()), new Tenant(Guid.NewGuid()), new Actor(),
            new UseCaseContext(new User(), new Metadata()), TimeProvider.System);
        UseCaseResult result = await handler.Handle(new ExportFsma204SpreadsheetQuery(product,
            from is null ? null : DateOnly.Parse(from), to is null ? null : DateOnly.Parse(to), null), default);
        Assert.Equal("BadRequest", result.GetType().GetProperty("Kind")!.GetValue(result));
        Assert.Contains(code, JsonSerializer.Serialize(result.GetType().GetProperty("Value")!.GetValue(result)));
        Assert.Empty(await db.AuditEvents.ToArrayAsync());
    }

    [Fact]
    public async Task Export_refuses_a_farm_outside_scope()
    {
        await using PlatformDbContext db = Database(Guid.NewGuid());
        var handler = new ExportFsma204SpreadsheetHandler(db, new Scope(Guid.NewGuid()), new Tenant(Guid.NewGuid()), new Actor(),
            new UseCaseContext(new User(), new Metadata()), TimeProvider.System);
        UseCaseResult result = await handler.Handle(new ExportFsma204SpreadsheetQuery("Lettuce", new DateOnly(2026, 6, 1),
            new DateOnly(2026, 6, 2), Guid.NewGuid()), default);
        Assert.Equal("NotFound", Assert.IsType<ContentResult>(result).Kind);
    }

    [Fact]
    public void Spreadsheet_neutralises_formulas_but_keeps_signed_coordinates()
    {
        var values = Fsma204Columns.All.ToDictionary(x => x, _ => (string?)null);
        values[Fsma204Columns.CriticalTrackingEvent] = "Shipping";
        values[Fsma204Columns.RecipientBusinessName] = "=HYPERLINK(\"x\")";
        values[Fsma204Columns.RecipientAddress] = "-17.800000, 31.000000";
        var record = new Fsma204Record(Fsma204CriticalTrackingEvent.Shipping, Guid.NewGuid(), Guid.NewGuid(), "L", new DateOnly(2026, 1, 1), values, []);
        string row = Fsma204SortableSpreadsheet.Write([record]).Split("\r\n")[1];
        Assert.Contains("\"'=HYPERLINK(\"\"x\"\")\"", row);
        Assert.Contains("\"-17.800000, 31.000000\"", row);
    }

    private static async Task<AutomatedComplianceResult> EvaluateAsync(PlatformDbContext db, Guid farmId, string key, string? scope = null)
    {
        var assessment = new ComplianceAssessment(Guid.NewGuid(), farmId, Guid.NewGuid(), "FSMA-1", new DateOnly(2026, 6, 30), null, scope);
        var control = new ComplianceControlPoint(Guid.NewGuid(), assessment.StandardVersionId, "C", "Control", "Control",
            ComplianceControlApplicability.Conditional, 1, true, key, "1.0.0", 1);
        return await new ComplianceEvaluationEngine(db).EvaluateAsync(assessment, control, Packed, default);
    }

    private sealed record Seed(Guid FarmId, Guid CropZoneId, Guid PackedLotId);

    private static async Task<Seed> SeedAsync(PlatformDbContext db, string? packingReference, string? repackReference)
    {
        Guid farmId = Guid.NewGuid(), fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid(), seasonId = Guid.NewGuid(), zoneId = Guid.NewGuid();
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        MultiPolygon boundary = factory.CreateMultiPolygon([factory.CreatePolygon([new(-119.81, 36.69), new(-119.79, 36.69),
            new(-119.79, 36.71), new(-119.81, 36.71), new(-119.81, 36.69)])]);
        db.Farms.Add(new Farm(farmId, Guid.NewGuid(), "Green Acres", "GA", "US", "UTC"));
        db.FarmFields.Add(new FarmField(fieldId, farmId, "North Block"));
        db.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2026, 1, 1), "test"));
        db.GrowingSeasons.Add(new GrowingSeason(seasonId, farmId, "Spring 2026", new DateOnly(2026, 3, 1), new DateOnly(2026, 7, 1), GrowingSeasonStatus.Active));
        db.CropZones.Add(new CropZone(zoneId, seasonId, fieldId, boundaryId, "North romaine", "Lettuce", "Romaine", boundary));
        Guid packhouseId = Guid.NewGuid();
        db.SiteInfrastructureAssets.Add(new SiteInfrastructureAsset(packhouseId, farmId, null, "PH", "Packhouse", InfrastructureAssetType.Processing,
            InfrastructureAssetStatus.Active, factory.CreatePoint(new Coordinate(-119.8, 36.7)), null, null, null, "{}"));

        // Harvesting, as recorded by the sync command processor.
        Guid harvestId = Guid.NewGuid();
        db.HarvestLots.Add(new HarvestLot(harvestId, zoneId, "H-0601", 1000, "kg", Harvested, Guid.NewGuid(), null));
        AddEvent(db, farmId, TraceEventType.Object, "harvesting", Harvested, zoneId, "HarvestLot", harvestId, "H-0601",
            (TraceObjectType.HarvestLot, harvestId, TraceObjectRole.Output, 1000m));

        // Initial packing, as recorded by CreateTransformation.
        Guid packedId = Guid.NewGuid();
        db.StorageLots.Add(new StorageLot(packedId, farmId, "TLC-0601-A", "Lettuce", "Romaine", 950, "kg", Packed, "Cold room 1"));
        Guid packingEvent = AddEvent(db, farmId, TraceEventType.Transformation, "packing", Packed, packhouseId, "Transformation", null, packingReference,
            (TraceObjectType.HarvestLot, harvestId, TraceObjectRole.Input, 1000m), (TraceObjectType.StorageLot, packedId, TraceObjectRole.Output, 950m));
        db.TraceLinks.Add(new TraceLink(Guid.NewGuid(), packingEvent, TraceObjectType.HarvestLot, harvestId, TraceObjectType.StorageLot, packedId, TraceRelationshipType.TransformedInto));

        // Transformation of part of the packed lot into a new lot.
        Guid repackedId = Guid.NewGuid();
        db.StorageLots.Add(new StorageLot(repackedId, farmId, "TLC-0602-B", "Lettuce", "Romaine", 190, "kg", Repacked, null));
        AddEvent(db, farmId, TraceEventType.Transformation, "repacking", Repacked, packhouseId, "Transformation", null, repackReference,
            (TraceObjectType.StorageLot, packedId, TraceObjectRole.Input, 200m), (TraceObjectType.StorageLot, repackedId, TraceObjectRole.Output, 190m));

        // Shipping and receipt, as recorded by CreateDelivery and ReceiveDelivery.
        Guid deliveryId = Guid.NewGuid();
        var delivery = new Delivery(deliveryId, farmId, "DN-100", "Fresh Foods DC", "1 Market St, Fresno, CA 93721", Shipped, "BOL-77");
        delivery.MarkReceived(Received);
        db.Deliveries.Add(delivery);
        db.DeliveryLines.Add(new DeliveryLine(Guid.NewGuid(), deliveryId, TraceObjectType.StorageLot, packedId, 500, "kg"));
        AddEvent(db, farmId, TraceEventType.Transaction, "shipping", Shipped, null, "DeliveryDispatch", deliveryId, "BOL-77",
            (TraceObjectType.Delivery, deliveryId, TraceObjectRole.Output, null), (TraceObjectType.StorageLot, packedId, TraceObjectRole.Input, 500m));
        AddEvent(db, farmId, TraceEventType.Transaction, "receiving", Received, null, "DeliveryReceipt", deliveryId, "BOL-77",
            (TraceObjectType.Delivery, deliveryId, TraceObjectRole.Subject, null));
        await db.SaveChangesAsync();
        return new Seed(farmId, zoneId, packedId);
    }

    private static async Task SeedOtherProductAsync(PlatformDbContext db, Seed seed)
    {
        Guid carrotId = Guid.NewGuid();
        db.StorageLots.Add(new StorageLot(carrotId, seed.FarmId, "TLC-CARROT", "Carrot", null, 10, "kg", Packed, null));
        AddEvent(db, seed.FarmId, TraceEventType.Transformation, "packing", Packed, null, "Transformation", null, "C-1",
            (TraceObjectType.StorageLot, seed.PackedLotId, TraceObjectRole.Input, 10m), (TraceObjectType.StorageLot, carrotId, TraceObjectRole.Output, 10m));
        await db.SaveChangesAsync();
    }

    private static Guid AddEvent(PlatformDbContext db, Guid farmId, TraceEventType type, string step, DateTimeOffset at, Guid? locationId,
        string sourceType, Guid? sourceId, string? reference, params (TraceObjectType Type, Guid Id, TraceObjectRole Role, decimal? Quantity)[] objects)
    {
        Guid eventId = Guid.NewGuid();
        db.TraceEvents.Add(new TraceEvent(eventId, farmId, type, step, "active", at, "facility", locationId, sourceType, sourceId ?? eventId, reference));
        foreach (var item in objects)
            db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, item.Type, item.Id, item.Role, item.Quantity, item.Quantity is null ? null : "kg"));
        return eventId;
    }

    private static PlatformDbContext Database(Guid tenantId) => new(
        new DbContextOptionsBuilder<PlatformDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new Tenant(tenantId));

    private sealed record Tenant(Guid TenantId) : ITenantContext { public bool IsResolved => true; }

    private sealed class Scope(Guid farmId) : IOrganisationScopeAccess
    {
        private readonly ResolvedOrganisationScope scope = new(Guid.NewGuid(), "root", new HashSet<Guid> { farmId }, new HashSet<Guid>());
        public Task<ResolvedOrganisationScope> ResolveAsync(CancellationToken cancellationToken) => Task.FromResult(scope);
        public Task<bool> CanAccessFarmAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(scope.AllowsFarm(id));
    }

    private sealed class Actor : IRequestActorContext
    {
        public bool IsResolved => true;
        public string Subject => "auditor@example.test";
        public Guid? MembershipId => null;
        public Guid? ScopeOrganisationNodeId => null;
        public TenantRole Role => TenantRole.Owner;
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public bool HasPermission(string permission) => true;
    }

    private sealed class User : ICurrentUser
    {
        public ClaimsPrincipal Principal { get; } = new(new ClaimsIdentity());
        public string CorrelationId => "test";
        public IPAddress? RemoteAddress => null;
        public string Method => "GET";
        public string Path => "/api/v1/traceability/fsma-204/sortable-spreadsheet";
        public string Header(string name) => string.Empty;
        public IReadOnlyList<string> HeaderValues(string name) => [];
    }

    private sealed class Metadata : IResponseMetadata
    {
        private readonly Dictionary<string, string?> values = [];
        public string? this[string name] { get => values.GetValueOrDefault(name); set => values[name] = value; }
    }
}
