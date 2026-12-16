using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Data;
using EdgIQ.MurimiOS.Infrastructure.Data.Interceptors;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace EdgIQ.MurimiOS.API.FunctionalTests;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using Delivery = global::EdgIQ.MurimiOS.Domain.Delivery.Delivery;
using DeliveryLine = global::EdgIQ.MurimiOS.Domain.Delivery.DeliveryLine;
using FarmField = global::EdgIQ.MurimiOS.Domain.FarmField.FarmField;
using FieldBoundaryVersion = global::EdgIQ.MurimiOS.Domain.FarmField.FieldBoundaryVersion;
using GrowingSeason = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeason;
using GrowingSeasonStatus = global::EdgIQ.MurimiOS.Domain.GrowingSeason.GrowingSeasonStatus;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using LivestockDispatch = global::EdgIQ.MurimiOS.Domain.LivestockDispatch.LivestockDispatch;
using LivestockDispatchPurpose = global::EdgIQ.MurimiOS.Domain.LivestockDispatch.LivestockDispatchPurpose;
using LivestockSubject = global::EdgIQ.MurimiOS.Domain.LivestockSubject.LivestockSubject;
using LivestockSubjectKind = global::EdgIQ.MurimiOS.Domain.LivestockSubject.LivestockSubjectKind;
using LivestockTreatment = global::EdgIQ.MurimiOS.Domain.LivestockTreatment.LivestockTreatment;
using StorageLot = global::EdgIQ.MurimiOS.Domain.StorageLot.StorageLot;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;
using TraceEventObject = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventObject;
using TraceEventType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventType;
using TraceLink = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceLink;
using TraceObjectRole = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectRole;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;
using TraceRelationshipType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceRelationshipType;
using VeterinaryMedicine = global::EdgIQ.MurimiOS.Domain.VeterinaryMedicine.VeterinaryMedicine;
using VeterinaryMedicineStockLot = global::EdgIQ.MurimiOS.Domain.VeterinaryMedicineStockLot.VeterinaryMedicineStockLot;

/// <summary>Task 15: retail disclosure for storage lots, deliveries and livestock products against PostgreSQL.</summary>
public sealed class RetailProductDisclosureIntegrationTests
{
    private static readonly DateTimeOffset Harvested = DateTimeOffset.Parse("2026-06-01T08:00:00Z");

    [IntegrationFact]
    public async Task Blended_delivery_discloses_each_origin_with_its_share_and_hides_unknown_contributors()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        using HttpClient anonymous = factory.CreateClient();
        await CreateFarmAsync(client, farmId, "Blend Farm");
        Guid foreignLot = Guid.NewGuid();
        Seeded seeded;
        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            Guid seasonId = Season(db, farmId);
            Guid zoneId = Zone(db, farmId, seasonId, "Tomato");
            Guid first = Lot(db, zoneId, 600), second = Lot(db, zoneId, 300);
            // The third input stands for a lot this tenant cannot read (another tenant's id).
            Guid storageLotId = Transform(db, farmId, 950, (first, 600), (second, 300), (foreignLot, 100));
            Guid deliveryId = Deliver(db, farmId, storageLotId, 500);
            await db.SaveChangesAsync();
            seeded = new(first, second, storageLotId, deliveryId);
        }

        Guid policyId = await PublishPolicyAsync(client, ["origin", "crop", "lotCode", "quantity", "lineage"], [farmId], null);
        (Guid tokenId, string token) = await IssueAsync(client, policyId, new { objectType = (int)TraceObjectType.Delivery, objectId = seeded.DeliveryId });

        JsonElement body = await ResolveAsync(anonymous, token);
        Assert.Equal((int)TraceObjectType.Delivery, body.GetProperty("product").GetProperty("objectType").GetInt32());
        Assert.Equal(500m, body.GetProperty("product").GetProperty("quantity").GetProperty("quantity").GetDecimal());
        JsonElement[] origins = body.GetProperty("origins").EnumerateArray().ToArray();
        Assert.Equal(3, origins.Length);
        Assert.Equal([0.6m, 0.3m, 0.1m], origins.Select(x => x.GetProperty("share").GetDecimal()).ToArray());
        Assert.Equal([300m, 150m, 50m], origins.Select(x => x.GetProperty("contribution").GetProperty("quantity").GetDecimal()).ToArray());
        Assert.True(origins[0].GetProperty("disclosed").GetBoolean());
        Assert.Equal("Tomato", origins[0].GetProperty("crop").GetString());
        Assert.Equal("Blend Farm", origins[1].GetProperty("origin").GetProperty("farm").GetString());
        Assert.False(origins[2].GetProperty("disclosed").GetBoolean());
        Assert.False(origins[2].TryGetProperty("lotCode", out _));
        Assert.True(body.GetProperty("lineageComplete").GetBoolean());
        string lineage = body.GetProperty("lineage").GetRawText();
        Assert.Contains(seeded.FirstLot.ToString(), lineage);
        Assert.DoesNotContain(foreignLot.ToString(), lineage);
        Assert.DoesNotContain(tenantId.ToString(), body.GetRawText());

        // A harvest-lot token on the same policy keeps today's response shape.
        (_, string harvestToken) = await IssueAsync(client, policyId, new { harvestLotId = seeded.FirstLot });
        JsonElement harvest = await ResolveAsync(anonymous, harvestToken);
        Assert.Equal("Tomato", harvest.GetProperty("crop").GetString());
        Assert.False(harvest.TryGetProperty("origins", out _));

        // Storage lot token through the same path; then revocation and retirement answer 404 as before.
        (_, string storageToken) = await IssueAsync(client, policyId, new { objectType = (int)TraceObjectType.StorageLot, objectId = seeded.StorageLotId });
        Assert.Equal(950m, (await ResolveAsync(anonymous, storageToken)).GetProperty("product").GetProperty("quantity").GetProperty("quantity").GetDecimal());
        // A product on a farm outside the policy cannot be issued a token.
        Guid otherFarm = Guid.NewGuid(), outsideLot = Guid.NewGuid();
        await CreateFarmAsync(client, otherFarm, "Other Farm");
        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            db.StorageLots.Add(new StorageLot(outsideLot, otherFarm, "P-OUTSIDE", "Tomato", null, 10, "kg", Harvested, null));
            await db.SaveChangesAsync();
        }
        HttpResponseMessage outside = await client.PostAsJsonAsync($"/api/v1/retail-transparency/policies/{policyId}/tokens", new { objectType = (int)TraceObjectType.StorageLot, objectId = outsideLot });
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        Assert.Contains("product_scope_invalid", await outside.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/retail-transparency/tokens/{tokenId}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/public/v1/transparency/{token}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/retail-transparency/policies/{policyId}/retire", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/public/v1/transparency/{storageToken}")).StatusCode);

    }

    [IntegrationFact]
    public async Task Granted_product_discloses_only_origins_the_grant_covers_through_security_definer_functions()
    {
        await using var factory = new MurimiApiFactory();
        Guid producerId = Guid.NewGuid(), retailerId = Guid.NewGuid(), farmId = Guid.NewGuid();
        using HttpClient producer = factory.CreateTenantClient(producerId);
        using HttpClient retailer = factory.CreateTenantClient(retailerId);
        using HttpClient anonymous = factory.CreateClient();
        await CreateFarmAsync(producer, farmId, "Contract Farm");
        Guid coveredSeason, coveredLot, uncoveredLot, storageLotId, outsideLotId;
        await using (PlatformDbContext db = CreateDb(producerId))
        {
            coveredSeason = Season(db, farmId);
            Guid otherSeason = Season(db, farmId);
            coveredLot = Lot(db, Zone(db, farmId, coveredSeason, "Maize"), 700);
            uncoveredLot = Lot(db, Zone(db, farmId, otherSeason, "Maize"), 300);
            storageLotId = Transform(db, farmId, 1000, (coveredLot, 700), (uncoveredLot, 300));
            outsideLotId = Guid.NewGuid();
            await db.SaveChangesAsync();
        }

        HttpResponseMessage relationship = await producer.PostAsJsonAsync("/api/v1/supply-network/relationships", new { counterpartyTenantId = retailerId, ourRole = 1, name = "Maize contract" });
        Assert.True(relationship.StatusCode == HttpStatusCode.Created, await relationship.Content.ReadAsStringAsync());
        Guid relationshipId = (await relationship.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        HttpResponseMessage accepted = await retailer.PostAsync($"/api/v1/supply-network/relationships/{relationshipId}/accept", null);
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());
        HttpResponseMessage grant = await producer.PostAsJsonAsync("/api/v1/supply-network/grants", new
        {
            relationshipId, name = "Retail origin", purpose = "Consumer transparency",
            entityCategories = new[] { "harvest-lots", "traceability" }, attributes = new[] { "*" },
            farmIds = new[] { farmId }, seasonIds = new[] { coveredSeason }, commodities = Array.Empty<string>(),
            validFrom = DateTimeOffset.UtcNow.AddMinutes(-5), validTo = (DateTimeOffset?)null, downstreamDisclosureAllowed = true
        });
        Assert.True(grant.StatusCode == HttpStatusCode.Created, await grant.Content.ReadAsStringAsync());
        Guid grantId = (await grant.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        Guid policyId = await PublishPolicyAsync(retailer, ["origin", "lotCode", "quantity", "lineage"], [], grantId);
        HttpResponseMessage outside = await retailer.PostAsJsonAsync($"/api/v1/retail-transparency/policies/{policyId}/tokens", new { objectType = (int)TraceObjectType.StorageLot, objectId = outsideLotId });
        Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        (_, string token) = await IssueAsync(retailer, policyId, new { objectType = (int)TraceObjectType.StorageLot, objectId = storageLotId });

        JsonElement body = await ResolveAsync(anonymous, token);
        JsonElement[] origins = body.GetProperty("origins").EnumerateArray().ToArray();
        Assert.Equal(2, origins.Length);
        Assert.True(origins[0].GetProperty("disclosed").GetBoolean());
        Assert.Equal(0.7m, origins[0].GetProperty("share").GetDecimal());
        Assert.Equal("Contract Farm", origins[0].GetProperty("origin").GetProperty("farm").GetString());
        Assert.True(origins[0].TryGetProperty("lotCode", out _));
        Assert.False(origins[1].GetProperty("disclosed").GetBoolean());
        Assert.Equal(0.3m, origins[1].GetProperty("share").GetDecimal());
        Assert.Equal(300m, origins[1].GetProperty("contribution").GetProperty("quantity").GetDecimal());
        Assert.False(origins[1].TryGetProperty("origin", out _));
        string lineage = body.GetProperty("lineage").GetRawText();
        Assert.Contains(coveredLot.ToString(), lineage);
        Assert.DoesNotContain(uncoveredLot.ToString(), lineage);

        // Once the grant is revoked the token no longer resolves.
        HttpResponseMessage revoked = await producer.PostAsJsonAsync($"/api/v1/supply-network/grants/{grantId}/revoke", new { reason = "Contract ended" });
        Assert.True(revoked.IsSuccessStatusCode, await revoked.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/public/v1/transparency/{token}")).StatusCode);
    }

    [IntegrationFact]
    public async Task Livestock_product_inside_a_withdrawal_period_cannot_be_issued_a_token()
    {
        await using var factory = new MurimiApiFactory();
        Guid tenantId = Guid.NewGuid(), farmId = Guid.NewGuid();
        using HttpClient client = factory.CreateTenantClient(tenantId);
        using HttpClient anonymous = factory.CreateClient();
        await CreateFarmAsync(client, farmId, "Hillside Dairy");
        DateTimeOffset treated = DateTimeOffset.Parse("2026-05-01T08:00:00Z");
        Guid clearDispatch = Guid.NewGuid(), overridden = Guid.NewGuid(), lateTreatment = Guid.NewGuid(), movement = Guid.NewGuid();
        await using (PlatformDbContext db = CreateDb(tenantId))
        {
            var cow = new LivestockSubject(Guid.NewGuid(), farmId, LivestockSubjectKind.Individual, "Daisy", "Cattle", "ZW-0001");
            var medicine = new VeterinaryMedicine(Guid.NewGuid(), farmId, "Oxytetracycline", "Oxytetracycline", "mL", 28, 96);
            var stock = new VeterinaryMedicineStockLot(Guid.NewGuid(), medicine.Id, "B-1", new DateOnly(2026, 4, 1), new DateOnly(2027, 4, 1), 500, "mL");
            db.LivestockSubjects.Add(cow); db.VeterinaryMedicines.Add(medicine); db.VeterinaryMedicineStockLots.Add(stock);
            db.LivestockTreatments.Add(new LivestockTreatment(Guid.NewGuid(), cow.Id, stock.Id, 10, "mL", "Intramuscular", treated, treated, 28, 96, Guid.NewGuid(), null));
            db.LivestockDispatches.Add(new LivestockDispatch(clearDispatch, cow.Id, LivestockDispatchPurpose.Slaughter, treated.AddDays(40), "Abattoir", null, null, null));
            db.LivestockDispatches.Add(new LivestockDispatch(overridden, cow.Id, LivestockDispatchPurpose.Slaughter, treated.AddDays(10), "Abattoir", treated.AddDays(28), "Welfare slaughter", "vet"));
            // Recorded before the treatment was synced, so the dispatch itself carries no hold.
            db.LivestockDispatches.Add(new LivestockDispatch(lateTreatment, cow.Id, LivestockDispatchPurpose.Sale, treated.AddDays(5), "Sale yard", null, null, null));
            db.LivestockDispatches.Add(new LivestockDispatch(movement, cow.Id, LivestockDispatchPurpose.Movement, treated.AddDays(50), "North paddock", null, null, null));
            await db.SaveChangesAsync();
        }

        Guid policyId = await PublishPolicyAsync(client, ["origin", "species", "dispatchedAt", "lineage"], [farmId], null);
        foreach (Guid blocked in new[] { overridden, lateTreatment })
        {
            HttpResponseMessage refused = await client.PostAsJsonAsync($"/api/v1/retail-transparency/policies/{policyId}/tokens", new { objectType = (int)TraceObjectType.LivestockDispatch, objectId = blocked });
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("withdrawal_hold_active", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"/api/v1/retail-transparency/policies/{policyId}/tokens", new { objectType = (int)TraceObjectType.LivestockDispatch, objectId = movement })).StatusCode);

        (_, string token) = await IssueAsync(client, policyId, new { objectType = (int)TraceObjectType.LivestockDispatch, objectId = clearDispatch });
        JsonElement body = await ResolveAsync(anonymous, token);
        Assert.True(body.GetProperty("product").GetProperty("withdrawalClear").GetBoolean());
        JsonElement origin = Assert.Single(body.GetProperty("origins").EnumerateArray());
        Assert.Equal("Cattle", origin.GetProperty("species").GetString());
        Assert.Equal("Hillside Dairy", origin.GetProperty("origin").GetProperty("farm").GetString());
    }

    private sealed record Seeded(Guid FirstLot, Guid SecondLot, Guid StorageLotId, Guid DeliveryId);

    private static async Task CreateFarmAsync(HttpClient client, Guid farmId, string name)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/farms", new { id = farmId, name, code = $"RP{farmId:N}"[..12], countryCode = "ZW", timeZone = "Africa/Harare" });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    private static async Task<Guid> PublishPolicyAsync(HttpClient client, string[] attributes, Guid[] farmIds, Guid? grantId)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync("/api/v1/retail-transparency/policies", new { name = "Shelf label", publicBrandName = "Murimi Market", attributes, farmIds, dataGrantId = grantId, locale = "en-ZW" });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        Guid policyId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/v1/retail-transparency/policies/{policyId}/publish", null)).StatusCode);
        return policyId;
    }

    private static async Task<(Guid TokenId, string Token)> IssueAsync(HttpClient client, Guid policyId, object request)
    {
        HttpResponseMessage issued = await client.PostAsJsonAsync($"/api/v1/retail-transparency/policies/{policyId}/tokens", request);
        Assert.True(issued.StatusCode == HttpStatusCode.Created, await issued.Content.ReadAsStringAsync());
        JsonElement body = await issued.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("token").GetProperty("id").GetGuid(), body.GetProperty("publicToken").GetString()!);
    }

    private static async Task<JsonElement> ResolveAsync(HttpClient anonymous, string token)
    {
        HttpResponseMessage resolved = await anonymous.GetAsync($"/api/public/v1/transparency/{token}");
        Assert.True(resolved.StatusCode == HttpStatusCode.OK, await resolved.Content.ReadAsStringAsync());
        return await resolved.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Guid Season(PlatformDbContext db, Guid farmId)
    {
        Guid id = Guid.NewGuid();
        db.GrowingSeasons.Add(new GrowingSeason(id, farmId, $"Season {id:N}"[..14], new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), GrowingSeasonStatus.Active));
        return id;
    }

    private static Guid Zone(PlatformDbContext db, Guid farmId, Guid seasonId, string crop)
    {
        Guid fieldId = Guid.NewGuid(), boundaryId = Guid.NewGuid(), zoneId = Guid.NewGuid();
        var geometry = new GeometryFactory(new PrecisionModel(), 4326);
        MultiPolygon boundary = geometry.CreateMultiPolygon([geometry.CreatePolygon([new(31.01, -17.81), new(31.02, -17.81), new(31.02, -17.80), new(31.01, -17.80), new(31.01, -17.81)])]);
        db.FarmFields.Add(new FarmField(fieldId, farmId, $"Field {fieldId:N}"[..12]));
        db.FieldBoundaryVersions.Add(new FieldBoundaryVersion(boundaryId, fieldId, boundary, new DateOnly(2026, 1, 1), "test"));
        db.CropZones.Add(new CropZone(zoneId, seasonId, fieldId, boundaryId, "Zone", crop, null, boundary));
        return zoneId;
    }

    private static Guid Lot(PlatformDbContext db, Guid zoneId, decimal kilograms)
    {
        Guid id = Guid.NewGuid();
        db.HarvestLots.Add(new HarvestLot(id, zoneId, $"H-{id:N}"[..16], kilograms, "kg", Harvested, Guid.NewGuid(), null));
        return id;
    }

    private static Guid Transform(PlatformDbContext db, Guid farmId, decimal output, params (Guid Lot, decimal Kilograms)[] inputs)
    {
        Guid eventId = Guid.NewGuid(), storageLotId = Guid.NewGuid();
        DateTimeOffset at = Harvested.AddHours(6);
        db.TraceEvents.Add(new TraceEvent(eventId, farmId, TraceEventType.Transformation, "packing", "active", at, "facility", null, "Transformation", eventId, null));
        db.StorageLots.Add(new StorageLot(storageLotId, farmId, $"P-{storageLotId:N}"[..16], "Blend", null, output, "kg", at, null));
        db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, TraceObjectType.StorageLot, storageLotId, TraceObjectRole.Output, output, "kg"));
        foreach ((Guid lot, decimal kilograms) in inputs)
        {
            db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, TraceObjectType.HarvestLot, lot, TraceObjectRole.Input, kilograms, "kg"));
            db.TraceLinks.Add(new TraceLink(Guid.NewGuid(), eventId, TraceObjectType.HarvestLot, lot, TraceObjectType.StorageLot, storageLotId, TraceRelationshipType.TransformedInto));
        }
        return storageLotId;
    }

    private static Guid Deliver(PlatformDbContext db, Guid farmId, Guid storageLotId, decimal kilograms)
    {
        Guid eventId = Guid.NewGuid(), deliveryId = Guid.NewGuid();
        DateTimeOffset at = Harvested.AddDays(1);
        db.Deliveries.Add(new Delivery(deliveryId, farmId, $"DN-{deliveryId:N}"[..12], "Murimi Market DC", "Harare", at, null));
        db.DeliveryLines.Add(new DeliveryLine(Guid.NewGuid(), deliveryId, TraceObjectType.StorageLot, storageLotId, kilograms, "kg"));
        db.TraceEvents.Add(new TraceEvent(eventId, farmId, TraceEventType.Transaction, "shipping", "in_transit", at, "destination", null, "DeliveryDispatch", deliveryId, null));
        db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, TraceObjectType.Delivery, deliveryId, TraceObjectRole.Output));
        db.TraceEventObjects.Add(new TraceEventObject(Guid.NewGuid(), eventId, TraceObjectType.StorageLot, storageLotId, TraceObjectRole.Input, kilograms, "kg"));
        db.TraceLinks.Add(new TraceLink(Guid.NewGuid(), eventId, TraceObjectType.StorageLot, storageLotId, TraceObjectType.Delivery, deliveryId, TraceRelationshipType.DeliveredAs));
        return deliveryId;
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
