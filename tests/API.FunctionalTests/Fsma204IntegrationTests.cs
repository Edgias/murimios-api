using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Data.Interceptors;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using ComplianceEvaluationResult = global::EdgIQ.MurimiOS.Domain.ComplianceAssessment.ComplianceEvaluationResult;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using Delivery = global::EdgIQ.MurimiOS.Domain.Delivery.Delivery;
using DeliveryLine = global::EdgIQ.MurimiOS.Domain.Delivery.DeliveryLine;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using InfrastructureAssetStatus = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.InfrastructureAssetStatus;
using InfrastructureAssetType = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.InfrastructureAssetType;
using SiteInfrastructureAsset = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.SiteInfrastructureAsset;
using StorageLot = global::EdgIQ.MurimiOS.Domain.StorageLot.StorageLot;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;
using TraceEventObject = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventObject;
using TraceEventType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventType;
using TraceObjectRole = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectRole;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;

public sealed class Fsma204IntegrationTests
{
    [IntegrationFact]
    public async Task Fsma_204_pack_evaluates_and_exports_against_postgresql()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid();
        Guid farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId, name = "Valley Greens", code = $"VG{farmId:N}"[..12], countryCode = "US", timeZone = "America/Los_Angeles"
        })).StatusCode);
        await SeedAsync(tenantId, farmId);

        HttpResponseMessage install = await client.PostAsync("/api/v1/compliance/standards/packs/fda-fsma-204-food-traceability-2022/install", null);
        Assert.True(install.StatusCode == HttpStatusCode.Created, await install.Content.ReadAsStringAsync());
        Guid standardId = (await install.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("standard").GetProperty("id").GetGuid();
        // A second tenant can install the same pack: identifiers are derived per tenant.
        using (HttpClient other = factory.CreateTenantClient(Guid.NewGuid()))
            Assert.Equal(HttpStatusCode.Created, (await other.PostAsync("/api/v1/compliance/standards/packs/fda-fsma-204-food-traceability-2022/install", null)).StatusCode);
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/v1/farms/{farmId}/compliance/assessments", new
        {
            standardVersionId = standardId, assessmentCode = "FSMA-2026-06", scheduledOn = new DateOnly(2026, 6, 30)
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Guid assessmentId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/farms/{farmId}/compliance/assessments/{assessmentId}/start", null)).StatusCode);
        HttpResponseMessage evaluated = await client.PostAsync($"/api/v1/farms/{farmId}/compliance/assessments/{assessmentId}/auto-evaluate", null);
        Assert.Equal(HttpStatusCode.OK, evaluated.StatusCode);
        Assert.Equal(0, (await evaluated.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("unsupported").GetArrayLength());

        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            var results = await (from evaluation in db.ComplianceControlEvaluations
                join control in db.ComplianceControlPoints on evaluation.ControlPointId equals control.Id
                where evaluation.AssessmentId == assessmentId
                select new { control.Code, evaluation.Result, evaluation.Notes }).ToDictionaryAsync(x => x.Code);
            Assert.Equal(ComplianceEvaluationResult.Conformant, results["FSMA-SHIP-05"].Result);
            Assert.Equal(ComplianceEvaluationResult.Conformant, results["FSMA-RECV-06"].Result);
            Assert.Equal(ComplianceEvaluationResult.Conformant, results["FSMA-TLC-08"].Result);
            Assert.Equal(ComplianceEvaluationResult.NotApplicable, results["FSMA-TRAN-07"].Result);
            // The packing transformation has no reference document, so packing and harvesting are incomplete.
            Assert.Equal(ComplianceEvaluationResult.NonConformant, results["FSMA-PACK-04"].Result);
            Assert.Contains("Reference Document Number", results["FSMA-PACK-04"].Notes);
            Assert.Equal(ComplianceEvaluationResult.NonConformant, results["FSMA-HAR-02"].Result);
        }

        HttpResponseMessage export = await client.GetAsync("/api/v1/traceability/fsma-204/sortable-spreadsheet?product=Lettuce&from=2026-06-01&to=2026-06-03");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("text/csv", export.Content.Headers.ContentType?.MediaType);
        string[] lines = (await export.Content.ReadAsStringAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Harvesting", "Initial Packing", "Shipping", "Receiving"], lines.Skip(1).Select(x => x.Split(',')[0]).ToArray());
        // Dates are the farm's local dates (America/Los_Angeles), not UTC.
        Assert.Contains("06/03/2026", lines[4]);

        await using (PlatformDbContext db = CreateDb(tenantId))
            Assert.Single(await db.AuditEvents.Where(x => x.EntityType == "Fsma204SortableSpreadsheet").ToArrayAsync());
    }

    private static async Task SeedAsync(Guid tenantId, Guid farmId)
    {
        await using PlatformDbContext db = CreateDb(tenantId);
        Guid fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid(), seasonId = Guid.NewGuid(), zoneId = Guid.NewGuid();
        Guid siteId = Guid.NewGuid(), harvestId = Guid.NewGuid(), packedId = Guid.NewGuid(), deliveryId = Guid.NewGuid();
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        MultiPolygon boundary = factory.CreateMultiPolygon([factory.CreatePolygon([new(-119.81, 36.69), new(-119.79, 36.69),
            new(-119.79, 36.71), new(-119.81, 36.71), new(-119.81, 36.69)])]);
        db.FarmFields.Add(new FarmField(fieldId, farmId, "North Block"));
        db.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2026, 1, 1), "test"));
        db.GrowingSeasons.Add(new GrowingSeason(seasonId, farmId, "Spring 2026", new DateOnly(2026, 3, 1), new DateOnly(2026, 7, 1), GrowingSeasonStatus.Active));
        db.CropZones.Add(new CropZone(zoneId, seasonId, fieldId, boundaryId, "North romaine", "Lettuce", "Romaine", boundary));
        db.SiteInfrastructureAssets.Add(new SiteInfrastructureAsset(siteId, farmId, null, "PH", "Packhouse", InfrastructureAssetType.Processing,
            InfrastructureAssetStatus.Active, factory.CreatePoint(new Coordinate(-119.8, 36.7)), null, null, null, "{}"));
        DateTimeOffset harvested = DateTimeOffset.Parse("2026-06-01T15:00:00Z"), packed = DateTimeOffset.Parse("2026-06-01T22:00:00Z");
        DateTimeOffset shipped = DateTimeOffset.Parse("2026-06-02T16:00:00Z"), received = DateTimeOffset.Parse("2026-06-04T05:00:00Z");
        db.HarvestLots.Add(new HarvestLot(harvestId, zoneId, $"H-{harvestId:N}"[..20], 1000, "kg", harvested, Guid.NewGuid(), null));
        Event(db, farmId, TraceEventType.Object, harvested, zoneId, "HarvestLot", harvestId, null, (TraceObjectType.HarvestLot, harvestId, TraceObjectRole.Output, 1000m));
        db.StorageLots.Add(new StorageLot(packedId, farmId, $"TLC-{packedId:N}"[..20], "Lettuce", "Romaine", 950, "kg", packed, null));
        Event(db, farmId, TraceEventType.Transformation, packed, siteId, "Transformation", null, null,
            (TraceObjectType.HarvestLot, harvestId, TraceObjectRole.Input, 1000m), (TraceObjectType.StorageLot, packedId, TraceObjectRole.Output, 950m));
        var delivery = new Delivery(deliveryId, farmId, "DN-1", "Fresh Foods DC", "1 Market St, Fresno, CA 93721", shipped, "BOL-1");
        delivery.MarkReceived(received);
        db.Deliveries.Add(delivery);
        db.DeliveryLines.Add(new DeliveryLine(Guid.NewGuid(), deliveryId, TraceObjectType.StorageLot, packedId, 500, "kg"));
        Event(db, farmId, TraceEventType.Transaction, shipped, null, "DeliveryDispatch", deliveryId, "BOL-1",
            (TraceObjectType.StorageLot, packedId, TraceObjectRole.Input, 500m));
        Event(db, farmId, TraceEventType.Transaction, received, null, "DeliveryReceipt", deliveryId, "BOL-1",
            (TraceObjectType.Delivery, deliveryId, TraceObjectRole.Subject, null));
        await db.SaveChangesAsync();
    }

    private static void Event(PlatformDbContext db, Guid farmId, TraceEventType type, DateTimeOffset at, Guid? locationId, string sourceType,
        Guid? sourceId, string? reference, params (TraceObjectType Type, Guid Id, TraceObjectRole Role, decimal? Quantity)[] objects)
    {
        Guid eventId = Guid.NewGuid();
        db.TraceEvents.Add(new TraceEvent(eventId, farmId, type, "step", "active", at, "facility", locationId, sourceType, sourceId ?? eventId, reference));
        foreach (var item in objects)
            db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, item.Type, item.Id, item.Role, item.Quantity, item.Quantity is null ? null : "kg"));
    }

    private static PlatformDbContext CreateDb(Guid tenantId)
    {
        var tenant = new TestTenantContext(tenantId);
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(MurimiApiFactory.ConnectionString, npgsql => npgsql.UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new TenantConnectionInterceptor(tenant))
            .Options;
        return new PlatformDbContext(options, tenant);
    }

    private sealed class TestTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }
}
