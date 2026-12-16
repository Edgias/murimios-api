using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Data.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using AgriculturalInput = global::EdgIQ.MurimiOS.Domain.AgriculturalInput.AgriculturalInput;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using EquipmentAsset = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentAsset;
using EquipmentType = global::EdgIQ.MurimiOS.Domain.EquipmentAsset.EquipmentType;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using InputStockLot = global::EdgIQ.MurimiOS.Domain.InputStockLot.InputStockLot;
using PlatformDbContext = global::EdgIQ.MurimiOS.Infrastructure.Data.PlatformDbContext;
using WorkOrder = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrder;
using WorkOrderPriority = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrderPriority;
using WorkOrderResource = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrderResource;
using WorkResourceType = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkResourceType;

public sealed class IsoXmlTaskDataIntegrationTests
{
    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    [IntegrationFact]
    public async Task Exported_work_order_round_trips_through_a_machine_and_applies_once()
    {
        await using var factory = new MurimiApiFactory();
        Seed seed = await SeedAsync(factory, reserveInput: true);
        using HttpClient client = seed.Client;

        HttpResponseMessage export = await client.PostAsJsonAsync($"/api/v1/connected/work-orders/{seed.WorkOrderId}/isoxml-export",
            new { equipmentId = seed.EquipmentId });
        Assert.Equal(HttpStatusCode.Created, export.StatusCode);
        JsonElement exportFile = await export.Content.ReadFromJsonAsync<JsonElement>();
        Guid exportId = exportFile.GetProperty("id").GetGuid();
        Assert.Equal(2, exportFile.GetProperty("direction").GetInt32()); // Export
        Assert.Equal(2, exportFile.GetProperty("status").GetInt32()); // Validated
        Assert.Equal(seed.WorkOrderId, exportFile.GetProperty("workOrderId").GetGuid());

        HttpResponseMessage download = await client.GetAsync($"/api/v1/connected/task-files/{exportId}/isoxml-export");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/zip", download.Content.Headers.ContentType?.MediaType);
        byte[] exported = await download.Content.ReadAsByteArrayAsync();
        Assert.Equal(exportFile.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(exported)));

        // A freshly exported (planned) file previews as blocked: the machine has not carried it out yet.
        Guid plannedImport = await RegisterImportAsync(factory, client, seed, exported, "TASKDATA-planned.zip");
        JsonElement plannedPreview = await GetPreviewAsync(client, plannedImport);
        JsonElement plannedTask = Assert.Single(plannedPreview.GetProperty("tasks").EnumerateArray());
        Assert.Equal("blocked", plannedTask.GetProperty("status").GetString());
        Assert.Contains(plannedTask.GetProperty("unmatched").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "time_missing");

        // The machine returns the same set with an effective time record and totals.
        byte[] executed = Execute(exported, totalMassKg: 290);
        Guid importId = await RegisterImportAsync(factory, client, seed, executed, "TASKDATA-done.zip");
        JsonElement preview = await GetPreviewAsync(client, importId);
        Assert.True(preview.GetProperty("interpreted").GetBoolean());
        JsonElement task = Assert.Single(preview.GetProperty("tasks").EnumerateArray());
        Assert.Equal("ready", task.GetProperty("status").GetString());
        Assert.Equal(seed.FieldId, task.GetProperty("field").GetProperty("fieldId").GetGuid());
        Assert.Equal("link", task.GetProperty("field").GetProperty("matchedBy").GetString());
        Assert.Equal(seed.WorkOrderId, task.GetProperty("workOrderId").GetGuid());
        Assert.Equal(seed.CropZoneId, task.GetProperty("cropZoneId").GetGuid());
        Assert.Equal("Fertiliser application", task.GetProperty("operationType").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-11-05T05:00:00Z"), task.GetProperty("startedAt").GetDateTimeOffset());
        JsonElement product = Assert.Single(task.GetProperty("products").EnumerateArray());
        Assert.Equal(seed.InputId, product.GetProperty("inputId").GetGuid());
        Assert.Equal(290m, product.GetProperty("quantity").GetDecimal());
        Assert.Equal("kg", product.GetProperty("unit").GetString());
        Assert.Equal(200m, product.GetProperty("plannedRatePerHa").GetDecimal());
        Assert.Equal("reserved_by_work_order", product.GetProperty("inventoryEffect").GetString());
        Assert.Contains(task.GetProperty("warnings").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "work_order_result_deferred");

        JsonElement applied = await ApplyAsync(client, importId);
        Assert.True(applied.GetProperty("status").GetInt32() == 3, applied.ToString()); // Applied
        JsonElement result = Assert.Single(applied.GetProperty("results").EnumerateArray());
        Assert.Equal("applied", result.GetProperty("outcome").GetString());
        Guid operationId = Assert.Single(result.GetProperty("operationIds").EnumerateArray()).GetGuid();

        JsonElement again = await ApplyAsync(client, importId);
        JsonElement repeat = Assert.Single(again.GetProperty("results").EnumerateArray());
        Assert.Equal("already_applied", repeat.GetProperty("outcome").GetString());
        Assert.Equal(operationId, Assert.Single(repeat.GetProperty("operationIds").EnumerateArray()).GetGuid());

        await using PlatformDbContext db = CreateDb(seed.TenantId);
        var operation = await db.FieldOperations.SingleAsync(value => value.Id == operationId);
        Assert.Equal((seed.FieldId, seed.CropZoneId, "Fertiliser application"), (operation.FieldId, operation.CropZoneId, operation.OperationType));
        Assert.Equal(1, await db.FieldOperations.CountAsync(value => value.FieldId == seed.FieldId));
        // The order is only planned, so the operation is not attached as a work-order result yet.
        Assert.False(await db.WorkOrderResults.AnyAsync(value => value.WorkOrderId == seed.WorkOrderId));
        Assert.Contains((await db.OutboxMessages.Where(value => value.TenantId == seed.TenantId && value.Type == "CropZoneOperation.Recorded")
            .Select(value => value.Payload).ToListAsync()), payload => payload.Contains(operationId.ToString()));
        Assert.Equal(1, await db.MachineryTaskApplications.CountAsync(value => value.TaskFileId == importId));
        Assert.Empty(await db.InventoryMovements.Where(value => value.OperationId == operationId).ToListAsync());
    }

    [IntegrationFact]
    public async Task Unmatched_tasks_block_only_themselves_and_matched_input_is_issued_from_stock_once()
    {
        await using var factory = new MurimiApiFactory();
        Seed seed = await SeedAsync(factory, reserveInput: false);
        using HttpClient client = seed.Client;
        byte[] archive = Zip(TwoTaskFile());
        Guid importId = await RegisterImportAsync(factory, client, seed, archive, "TASKDATA-two.zip");

        JsonElement preview = await GetPreviewAsync(client, importId);
        JsonElement[] tasks = preview.GetProperty("tasks").EnumerateArray().ToArray();
        Assert.Equal(["TASKDATA/TLG00001.BIN"], preview.GetProperty("skippedBinaryFiles").EnumerateArray().Select(value => value.GetString()));
        JsonElement ready = tasks.Single(value => value.GetProperty("taskId").GetString() == "TSK1");
        Assert.Equal("ready", ready.GetProperty("status").GetString());
        Assert.Equal("geometry", ready.GetProperty("field").GetProperty("matchedBy").GetString());
        JsonElement product = Assert.Single(ready.GetProperty("products").EnumerateArray());
        Assert.Equal(("issue", seed.LotId), (product.GetProperty("inventoryEffect").GetString(), product.GetProperty("stockLotId").GetGuid()));
        Assert.Contains(ready.GetProperty("warnings").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "time_logs_skipped");
        JsonElement blocked = tasks.Single(value => value.GetProperty("taskId").GetString() == "TSK2");
        Assert.Equal("blocked", blocked.GetProperty("status").GetString());
        Assert.Contains(blocked.GetProperty("unmatched").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "field_unmatched");
        Assert.Contains(blocked.GetProperty("unmatched").EnumerateArray(), issue => issue.GetProperty("code").GetString() == "product_unmatched");

        JsonElement applied = await ApplyAsync(client, importId);
        Assert.Equal(2, applied.GetProperty("status").GetInt32()); // Validated
        JsonElement[] results = applied.GetProperty("results").EnumerateArray().ToArray();
        JsonElement first = results.Single(value => value.GetProperty("taskId").GetString() == "TSK1");
        Assert.Equal("applied", first.GetProperty("outcome").GetString());
        Guid movementId = Assert.Single(first.GetProperty("inventoryMovementIds").EnumerateArray()).GetGuid();
        Assert.Equal("blocked", results.Single(value => value.GetProperty("taskId").GetString() == "TSK2").GetProperty("outcome").GetString());

        JsonElement again = await ApplyAsync(client, importId);
        Assert.Equal("already_applied", again.GetProperty("results").EnumerateArray()
            .Single(value => value.GetProperty("taskId").GetString() == "TSK1").GetProperty("outcome").GetString());

        await using PlatformDbContext db = CreateDb(seed.TenantId);
        Assert.Equal(50_000m - 250m, (await db.InputStockLots.SingleAsync(value => value.Id == seed.LotId)).QuantityOnHand);
        var movement = await db.InventoryMovements.SingleAsync(value => value.StockLotId == seed.LotId);
        Assert.Equal(movementId, movement.Id);
        Assert.Equal(250m, movement.Quantity);
        var operation = await db.FieldOperations.SingleAsync(value => value.Id == movement.OperationId);
        Assert.Equal(("InputApplication", seed.CropZoneId), (operation.OperationType, operation.CropZoneId));
        Assert.Equal(1, await db.MachineryTaskApplications.CountAsync(value => value.TaskFileId == importId));
        // Application records are append-only in the database as well as in the context.
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"DELETE FROM connected.machinery_task_applications WHERE task_file_id = {importId}"));
    }

    [IntegrationFact]
    public async Task Metadata_only_formats_are_reported_as_not_interpreted()
    {
        await using var factory = new MurimiApiFactory();
        Seed seed = await SeedAsync(factory, reserveInput: false);
        using HttpClient client = seed.Client;
        Guid fileId = Guid.NewGuid();
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/v1/connected/farms/{seed.FarmId}/task-files", new
        {
            id = fileId, equipmentId = seed.EquipmentId, direction = 1, format = 2, fileName = "plan.adm",
            objectKey = $"{seed.TenantId:N}/imports/{Guid.NewGuid():N}", byteSize = 10, sha256 = new string('b', 64),
            schemaVersion = 1, mappingVersion = "adapt-v1"
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        JsonElement preview = await GetPreviewAsync(client, fileId);
        Assert.False(preview.GetProperty("interpreted").GetBoolean());
        Assert.Contains("not interpreted", preview.GetProperty("notInterpretedReason").GetString());
        HttpResponseMessage apply = await client.PostAsJsonAsync($"/api/v1/connected/task-files/{fileId}/isoxml-apply", new { });
        Assert.Equal(HttpStatusCode.Conflict, apply.StatusCode);
    }

    private static async Task<JsonElement> GetPreviewAsync(HttpClient client, Guid taskFileId)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/v1/connected/task-files/{taskFileId}/isoxml-preview");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> ApplyAsync(HttpClient client, Guid taskFileId)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/v1/connected/task-files/{taskFileId}/isoxml-apply", new { });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<Guid> RegisterImportAsync(MurimiApiFactory factory, HttpClient client, Seed seed, byte[] content, string fileName)
    {
        Guid uploadId = Guid.NewGuid();
        string objectKey;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            IMediaStorage storage = scope.ServiceProvider.GetRequiredService<IMediaStorage>();
            await using var source = new MemoryStream(content);
            objectKey = await storage.PutImportAsync(seed.TenantId, uploadId, "application/zip", source, content.Length, default);
        }
        Guid fileId = Guid.NewGuid();
        HttpResponseMessage created = await client.PostAsJsonAsync($"/api/v1/connected/farms/{seed.FarmId}/task-files", new
        {
            id = fileId, equipmentId = seed.EquipmentId, direction = 1, format = 1, fileName, objectKey,
            byteSize = content.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(content)), schemaVersion = 4,
            mappingVersion = "isoxml-v4", externalTaskId = fileName
        });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        return fileId;
    }

    /// <summary>Adds what a task controller writes back: a completed status, an effective time record and an applied total.</summary>
    private static byte[] Execute(byte[] exported, long totalMassKg)
    {
        var entries = new List<(string Name, byte[] Content)>();
        using (var archive = new ZipArchive(new MemoryStream(exported)))
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                using var buffer = new MemoryStream();
                using (Stream stream = entry.Open()) stream.CopyTo(buffer);
                byte[] content = buffer.ToArray();
                if (entry.Name == "TASKDATA.XML")
                {
                    XDocument document = XDocument.Parse(Encoding.UTF8.GetString(content));
                    XElement task = document.Root!.Element("TSK")!;
                    task.SetAttributeValue("G", "4");
                    task.Add(new XElement("TIM", new XAttribute("A", "2026-11-05T07:00:00"), new XAttribute("B", "2026-11-05T09:30:00"),
                        new XAttribute("D", "4"), new XElement("DLV", new XAttribute("A", "0051"), new XAttribute("B", totalMassKg), new XAttribute("C", "DET1"))));
                    content = Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));
                }
                entries.Add((entry.FullName, content));
            }
        return Zip(entries.ToArray());
    }

    private static (string, byte[])[] TwoTaskFile() =>
    [
        ("TASKDATA/TASKDATA.XML", Encoding.UTF8.GetBytes("""
            <?xml version="1.0" encoding="UTF-8"?>
            <ISO11783_TaskData VersionMajor="3" VersionMinor="3" ManagementSoftwareManufacturer="Other FMIS" DataTransferOrigin="2">
              <PFD A="PFD1" C="Inside the field" D="80000">
                <PLN A="1"><LSG A="1">
                  <PNT A="2" C="-17.7990" D="31.0010"/><PNT A="2" C="-17.7990" D="31.0090"/>
                  <PNT A="2" C="-17.7910" D="31.0090"/><PNT A="2" C="-17.7910" D="31.0010"/>
                </LSG></PLN>
              </PFD>
              <PFD A="PFD2" C="Far away" D="80000">
                <PLN A="1"><LSG A="1">
                  <PNT A="2" C="-18.5" D="32.0"/><PNT A="2" C="-18.5" D="32.01"/><PNT A="2" C="-18.49" D="32.01"/>
                </LSG></PLN>
              </PFD>
              <PDT A="PDT1" B="urea 46"/>
              <PDT A="PDT2" B="Unknown blend"/>
              <TSK A="TSK1" B="Top dressing" E="PFD1" G="4">
                <PAN A="PDT1"/>
                <TIM A="2026-11-06T06:00:00Z" B="2026-11-06T08:00:00Z" D="4"><DLV A="0051" B="250" C="DET1"/><DLV A="0074" B="78000" C="DET1"/></TIM>
                <TLG A="TLG00001"/>
              </TSK>
              <TSK A="TSK2" B="Elsewhere" E="PFD2" G="4">
                <PAN A="PDT2"/>
                <TIM A="2026-11-06T09:00:00Z" C="1800" D="4"><DLV A="0051" B="40"/></TIM>
              </TSK>
            </ISO11783_TaskData>
            """)),
        ("TASKDATA/TLG00001.BIN", new byte[] { 0, 1, 2, 3 })
    ];

    private static byte[] Zip(params (string Name, byte[] Content)[] entries)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            foreach ((string name, byte[] content) in entries)
            {
                using Stream stream = archive.CreateEntry(name).Open();
                stream.Write(content);
            }
        return output.ToArray();
    }

    private static async Task<Seed> SeedAsync(MurimiApiFactory factory, bool reserveInput)
    {
        Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid(), fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid();
        HttpClient client = factory.CreateTenantClient(tenantId);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/v1/farms", new
        {
            id = farmId, name = "ISOXML Farm", code = $"IX{farmId:N}"[..12], countryCode = "ZW", timeZone = "Africa/Harare"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync($"/api/v1/farms/{farmId}/fields", new
        {
            id = fieldId, boundaryId, name = "North block", validFrom = new DateOnly(2025, 1, 1),
            exterior = new[]
            {
                new { longitude = 31.00, latitude = -17.80 }, new { longitude = 31.01, latitude = -17.80 },
                new { longitude = 31.01, latitude = -17.79 }, new { longitude = 31.00, latitude = -17.79 },
                new { longitude = 31.00, latitude = -17.80 }
            },
            source = "integration-test"
        })).StatusCode);

        Guid inputId = Guid.NewGuid(), lotId = Guid.NewGuid(), seasonId = Guid.NewGuid(), cropZoneId = Guid.NewGuid();
        Guid equipmentId = Guid.NewGuid(), workOrderId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            MultiPolygon boundary = Factory.CreateMultiPolygon([Factory.CreatePolygon([
                new Coordinate(31.00, -17.80), new Coordinate(31.01, -17.80), new Coordinate(31.01, -17.79),
                new Coordinate(31.00, -17.79), new Coordinate(31.00, -17.80)])]);
            db.AgriculturalInputs.Add(new AgriculturalInput(inputId, farmId, "Urea 46", "Fertiliser", "kg"));
            db.InputStockLots.Add(new InputStockLot(lotId, inputId, "UREA-LOT-1", new DateOnly(2026, 9, 1), new DateOnly(2027, 9, 1), 50_000m, "kg"));
            db.GrowingSeasons.Add(new GrowingSeason(seasonId, farmId, "Summer 2026/27", new DateOnly(2026, 9, 1), new DateOnly(2027, 4, 30), GrowingSeasonStatus.Active));
            db.CropZones.Add(new CropZone(cropZoneId, seasonId, fieldId, boundaryId, "North maize", "Maize", null, boundary));
            db.EquipmentAssets.Add(new EquipmentAsset(equipmentId, farmId, "SPR-01", "Spreader", EquipmentType.Implement, "Test", "S1", "SN-9", 2024));
            var order = new WorkOrder(workOrderId, farmId, $"WO-{workOrderId:N}"[..12], "Top dressing", "Fertiliser application",
                WorkOrderPriority.Normal, now, now.AddDays(1), "Spread urea at 200 kg/ha.", "integration-bootstrap", now,
                fieldId, boundaryId, cropZoneId);
            order.Plan(now);
            db.WorkOrders.Add(order);
            await db.SaveChangesAsync();
            if (reserveInput)
            {
                decimal areaHa = (await db.CropZones.SingleAsync(value => value.Id == cropZoneId)).AreaHa;
                db.WorkOrderResources.Add(new WorkOrderResource(Guid.NewGuid(), workOrderId, WorkResourceType.Input, "Urea 46",
                    Math.Round(200m * areaHa, 6), "kg", 0.5m, "USD", inputId, lotId));
                await db.SaveChangesAsync();
            }
        }
        return new Seed(client, tenantId, farmId, fieldId, cropZoneId, inputId, lotId, equipmentId, workOrderId);
    }

    private static PlatformDbContext CreateDb(Guid tenantId)
    {
        var tenant = new TestTenantContext(tenantId);
        var options = new DbContextOptionsBuilder<PlatformDbContext>()
            .UseNpgsql(MurimiApiFactory.ConnectionString, npgsql => npgsql.UseNetTopologySuite())
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new TenantConnectionInterceptor(tenant)).Options;
        return new PlatformDbContext(options, tenant);
    }

    private sealed record Seed(HttpClient Client, Guid TenantId, Guid FarmId, Guid FieldId, Guid CropZoneId, Guid InputId,
        Guid LotId, Guid EquipmentId, Guid WorkOrderId);

    private sealed class TestTenantContext(Guid tenantId) : ITenantContext
    {
        public Guid TenantId { get; } = tenantId;
        public bool IsResolved => true;
    }
}
