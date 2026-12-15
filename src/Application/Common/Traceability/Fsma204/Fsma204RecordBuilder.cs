using System.Globalization;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using static EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204.Fsma204Columns;

namespace EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;
using CropZone = global::EdgIQ.MurimiOS.Domain.CropZone.CropZone;
using Delivery = global::EdgIQ.MurimiOS.Domain.Delivery.Delivery;
using DeliveryLine = global::EdgIQ.MurimiOS.Domain.Delivery.DeliveryLine;
using Farm = global::EdgIQ.MurimiOS.Domain.Farm.Farm;
using HarvestLot = global::EdgIQ.MurimiOS.Domain.HarvestLot.HarvestLot;
using SiteInfrastructureAsset = global::EdgIQ.MurimiOS.Domain.SiteInfrastructureAsset.SiteInfrastructureAsset;
using StorageLot = global::EdgIQ.MurimiOS.Domain.StorageLot.StorageLot;
using TraceEvent = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEvent;
using TraceEventObject = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceEventObject;
using TraceObjectRole = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectRole;
using TraceObjectType = global::EdgIQ.MurimiOS.Domain.TraceEvent.TraceObjectType;

/// <summary>One sortable-spreadsheet row: the Key Data Elements of one Critical Tracking Event for one lot.</summary>
public sealed record Fsma204Record(Fsma204CriticalTrackingEvent Event, Guid FarmId, Guid EventId, string LotReference,
    DateOnly EventDate, IReadOnlyDictionary<string, string?> Values, IReadOnlyList<string> MissingElements)
{
    public string? this[string column] => Values.GetValueOrDefault(column);
}

/// <summary>
/// Builds FSMA 204 Key Data Element records from MurimiOS traceability data: harvest lots,
/// transformations (initial packing and later transformation), deliveries and receipts.
/// Shared by the fsma204.* compliance evaluators and the sortable spreadsheet export so that
/// both read the same mapping.
/// </summary>
public sealed class Fsma204RecordBuilder(IPlatformDbContext db)
{
    private const string HarvestSource = "HarvestLot";
    private const string TransformationSource = "Transformation";
    private const string DispatchSource = "DeliveryDispatch";
    private const string ReceiptSource = "DeliveryReceipt";

    /// <summary>Builds records for the given farms whose event date (farm local time) falls in the range.</summary>
    public async Task<IReadOnlyList<Fsma204Record>> BuildAsync(IReadOnlyCollection<Guid> farmIds, DateOnly? from, DateOnly? to,
        CancellationToken ct)
    {
        if (farmIds.Count == 0) return [];
        Guid[] farmIdArray = farmIds.Distinct().ToArray();
        Dictionary<Guid, Farm> farms = await db.Farms.AsNoTracking().Where(x => farmIdArray.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        if (farms.Count == 0) return [];

        // Widen the UTC window by a day each side; the exact local-date filter is applied per row.
        DateTimeOffset? fromUtc = from is { } f ? new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(-1) : null;
        DateTimeOffset? toUtc = to is { } t ? new DateTimeOffset(t.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).AddDays(2) : null;
        string[] sources = [HarvestSource, TransformationSource, DispatchSource, ReceiptSource];
        IQueryable<TraceEvent> eventQuery = db.TraceEvents.AsNoTracking()
            .Where(x => farmIdArray.Contains(x.FarmId) && sources.Contains(x.SourceType));
        if (fromUtc is { } lower) eventQuery = eventQuery.Where(x => x.OccurredAt >= lower);
        if (toUtc is { } upper) eventQuery = eventQuery.Where(x => x.OccurredAt < upper);
        TraceEvent[] events = await eventQuery.OrderBy(x => x.OccurredAt).ToArrayAsync(ct);
        if (events.Length == 0) return [];

        var context = await LoadContextAsync(farms, events, ct);
        var records = new List<Fsma204Record>();
        foreach (TraceEvent traceEvent in events)
        {
            Farm farm = farms[traceEvent.FarmId];
            DateOnly eventDate = LocalDate(traceEvent.OccurredAt, farm);
            if (from is { } fromDate && eventDate < fromDate) continue;
            if (to is { } toDate && eventDate > toDate) continue;
            records.AddRange(traceEvent.SourceType switch
            {
                HarvestSource => Harvesting(traceEvent, farm, eventDate, context),
                TransformationSource => Transformations(traceEvent, farm, eventDate, context),
                DispatchSource => Shipping(traceEvent, farm, eventDate, context),
                ReceiptSource => Receiving(traceEvent, farm, eventDate, context),
                _ => []
            });
        }
        return records;
    }

    private async Task<Context> LoadContextAsync(Dictionary<Guid, Farm> farms, TraceEvent[] events, CancellationToken ct)
    {
        Guid[] farmIds = farms.Keys.ToArray();
        var farmBoundaries = await (from field in db.FarmFields.AsNoTracking()
            join boundary in db.FieldBoundaryVersions.AsNoTracking() on field.Id equals boundary.FieldId
            where farmIds.Contains(field.FarmId) && boundary.ValidTo == null
            select new { field.FarmId, boundary.Boundary }).ToArrayAsync(ct);
        Dictionary<Guid, string?> farmCoordinates = farmIds.ToDictionary(id => id, id =>
        {
            Geometry[] geometries = farmBoundaries.Where(x => x.FarmId == id).Select(x => (Geometry)x.Boundary).ToArray();
            if (geometries.Length == 0) return null;
            var envelope = new Envelope();
            foreach (Geometry geometry in geometries) envelope.ExpandToInclude(geometry.EnvelopeInternal);
            return Coordinates(envelope.Centre.Y, envelope.Centre.X);
        });

        // Every lot touched by an in-range event, plus the transformation inputs and outputs those lots link to.
        Guid[] eventIds = events.Select(x => x.Id).ToArray();
        TraceEventObject[] eventObjects = await db.TraceEventObjects.AsNoTracking().Where(x => eventIds.Contains(x.EventId)).ToArrayAsync(ct);
        Guid[] deliveryIds = events.Where(x => x.SourceType is DispatchSource or ReceiptSource).Select(x => x.SourceId).Distinct().ToArray();
        Dictionary<Guid, Delivery> deliveries = await db.Deliveries.AsNoTracking().Where(x => deliveryIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        DeliveryLine[] lines = await db.DeliveryLines.AsNoTracking().Where(x => deliveryIds.Contains(x.DeliveryId)).ToArrayAsync(ct);

        Guid[] harvestIds = events.Where(x => x.SourceType == HarvestSource).Select(x => x.SourceId)
            .Concat(eventObjects.Where(x => x.ObjectType == TraceObjectType.HarvestLot).Select(x => x.ObjectId))
            .Concat(lines.Where(x => x.SourceType == TraceObjectType.HarvestLot).Select(x => x.SourceId)).Distinct().ToArray();
        Guid[] storageIds = eventObjects.Where(x => x.ObjectType == TraceObjectType.StorageLot).Select(x => x.ObjectId)
            .Concat(lines.Where(x => x.SourceType == TraceObjectType.StorageLot).Select(x => x.SourceId)).Distinct().ToArray();

        Dictionary<Guid, HarvestLot> harvestLots = await db.HarvestLots.AsNoTracking().Where(x => harvestIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        Dictionary<Guid, StorageLot> storageLots = await db.StorageLots.AsNoTracking().Where(x => storageIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        Guid[] zoneIds = harvestLots.Values.Select(x => x.CropZoneId).Distinct().ToArray();
        Dictionary<Guid, CropZone> zones = await db.CropZones.AsNoTracking().Where(x => zoneIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        Guid[] fieldIds = zones.Values.Select(x => x.FieldId).Distinct().ToArray();
        Dictionary<Guid, string> fieldNames = await db.FarmFields.AsNoTracking().Where(x => fieldIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        // Where each harvest lot went next: a delivery or a packing (transformation) event.
        var harvestDeliveries = await (from line in db.DeliveryLines.AsNoTracking()
            join delivery in db.Deliveries.AsNoTracking() on line.DeliveryId equals delivery.Id
            where line.SourceType == TraceObjectType.HarvestLot && harvestIds.Contains(line.SourceId)
            orderby delivery.DispatchedAt
            select new { line.SourceId, delivery }).ToArrayAsync(ct);
        var harvestPackings = await (from item in db.TraceEventObjects.AsNoTracking()
            join traceEvent in db.TraceEvents.AsNoTracking() on item.EventId equals traceEvent.Id
            where item.ObjectType == TraceObjectType.HarvestLot && item.Role == TraceObjectRole.Input
                && harvestIds.Contains(item.ObjectId) && traceEvent.SourceType == TransformationSource
            orderby traceEvent.OccurredAt
            select new { item.ObjectId, traceEvent }).ToArrayAsync(ct);

        // Where each packed or transformed lot got its traceability lot code (TLC source).
        var storageOrigins = await (from item in db.TraceEventObjects.AsNoTracking()
            join traceEvent in db.TraceEvents.AsNoTracking() on item.EventId equals traceEvent.Id
            where item.ObjectType == TraceObjectType.StorageLot && item.Role == TraceObjectRole.Output
                && storageIds.Contains(item.ObjectId) && traceEvent.SourceType == TransformationSource
            select new { item.ObjectId, traceEvent }).ToArrayAsync(ct);

        Guid?[] locationIds = events.Select(x => x.LocationId).Concat(harvestPackings.Select(x => x.traceEvent.LocationId))
            .Concat(storageOrigins.Select(x => x.traceEvent.LocationId)).Where(x => x.HasValue).Distinct().ToArray();
        Dictionary<Guid, SiteInfrastructureAsset> sites = await db.SiteInfrastructureAssets.AsNoTracking()
            .Where(x => locationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        Guid[] originFarmIds = storageOrigins.Select(x => x.traceEvent.FarmId).Concat(harvestDeliveries.Select(x => x.delivery.FarmId))
            .Where(x => !farms.ContainsKey(x)).Distinct().ToArray();
        Dictionary<Guid, Farm> allFarms = new(farms);
        foreach (Farm farm in await db.Farms.AsNoTracking().Where(x => originFarmIds.Contains(x.Id)).ToArrayAsync(ct)) allFarms[farm.Id] = farm;

        return new Context(allFarms, farmCoordinates, eventObjects.ToLookup(x => x.EventId), deliveries, lines.ToLookup(x => x.DeliveryId),
            harvestLots, storageLots, zones, fieldNames,
            harvestDeliveries.GroupBy(x => x.SourceId).ToDictionary(x => x.Key, x => x.First().delivery),
            harvestPackings.GroupBy(x => x.ObjectId).ToDictionary(x => x.Key, x => x.First().traceEvent),
            storageOrigins.GroupBy(x => x.ObjectId).ToDictionary(x => x.Key, x => x.First().traceEvent), sites);
    }

    private static IEnumerable<Fsma204Record> Harvesting(TraceEvent traceEvent, Farm farm, DateOnly eventDate, Context context)
    {
        if (!context.HarvestLots.TryGetValue(traceEvent.SourceId, out HarvestLot? lot)) yield break;
        var values = Row(Fsma204CriticalTrackingEvent.Harvesting);
        var required = new List<string>(Fsma204KeyDataElements.Required(Fsma204CriticalTrackingEvent.Harvesting));
        HarvestOrigin(values, lot, farm, context);
        values[Quantity] = Number(lot.EnteredQuantity);
        values[UnitOfMeasure] = lot.EnteredUnit;
        values[EventDate] = Date(eventDate);
        if (context.HarvestDeliveries.TryGetValue(lot.Id, out Delivery? delivery))
        {
            values[RecipientBusinessName] = delivery.Recipient;
            values[RecipientAddress] = delivery.Destination;
            values[ReferenceDocumentType] = "Delivery note";
            values[ReferenceDocumentNumber] = delivery.DeliveryNumber;
            AddReference2(values, delivery.TransactionReference);
            required.AddRange([RecipientBusinessName, RecipientAddress, ReferenceDocumentType, ReferenceDocumentNumber]);
        }
        else if (context.HarvestPackings.TryGetValue(lot.Id, out TraceEvent? packing))
        {
            Location location = EventLocation(packing, context);
            values[RecipientBusinessName] = location.Name;
            values[RecipientAddress] = location.Address;
            values[ReferenceDocumentType] = packing.TransactionReference is null ? null : "Packing record";
            values[ReferenceDocumentNumber] = packing.TransactionReference;
            required.AddRange([RecipientBusinessName, RecipientAddress, ReferenceDocumentType, ReferenceDocumentNumber]);
        }
        yield return Record(Fsma204CriticalTrackingEvent.Harvesting, traceEvent, farm, lot.LotCode, eventDate, values, required);
    }

    private static IEnumerable<Fsma204Record> Transformations(TraceEvent traceEvent, Farm farm, DateOnly eventDate, Context context)
    {
        TraceEventObject[] objects = context.EventObjects[traceEvent.Id].ToArray();
        TraceEventObject[] inputs = objects.Where(x => x.Role == TraceObjectRole.Input).ToArray();
        TraceEventObject[] outputs = objects.Where(x => x.Role == TraceObjectRole.Output && x.ObjectType == TraceObjectType.StorageLot).ToArray();
        Location location = EventLocation(traceEvent, context);
        foreach (TraceEventObject output in outputs)
        {
            if (!context.StorageLots.TryGetValue(output.ObjectId, out StorageLot? packed)) continue;
            foreach (TraceEventObject input in inputs)
            {
                bool initialPacking = input.ObjectType == TraceObjectType.HarvestLot;
                Fsma204CriticalTrackingEvent cte = initialPacking ? Fsma204CriticalTrackingEvent.InitialPacking : Fsma204CriticalTrackingEvent.Transformation;
                var values = Row(cte);
                values[TraceabilityLotCode] = packed.LotCode;
                SetLocation(values, TlcSourceBusinessName, TlcSourceAddress, TlcSourceCountry, location);
                SetProduct(values, packed.Crop, packed.Variety);
                values[Quantity] = Number(packed.EnteredQuantity);
                values[UnitOfMeasure] = packed.EnteredUnit;
                values[InputQuantity] = Number(input.EnteredQuantity);
                values[InputUnitOfMeasure] = input.EnteredUnit;
                if (initialPacking && context.HarvestLots.TryGetValue(input.ObjectId, out HarvestLot? harvested))
                {
                    // Transformation inputs always come from the event's farm (CreateTransformation enforces one farm).
                    HarvestOrigin(values, harvested, farm, context);
                    values[InputTraceabilityLotCode] = harvested.LotCode;
                    values[InputProductDescription] = Describe(values[Commodity], values[Variety]);
                    // The packed food keeps the commodity of the harvested food.
                    values[Commodity] = packed.Crop;
                    values[Variety] = packed.Variety;
                }
                else if (context.StorageLots.TryGetValue(input.ObjectId, out StorageLot? source))
                {
                    values[InputTraceabilityLotCode] = source.LotCode;
                    values[InputProductDescription] = Describe(source.Crop, source.Variety);
                }
                SetLocation(values, EventLocationBusinessName, EventLocationAddress, EventLocationCountry, location);
                values[EventDate] = Date(eventDate);
                values[ReferenceDocumentType] = traceEvent.TransactionReference is null ? null : initialPacking ? "Packing record" : "Production record";
                values[ReferenceDocumentNumber] = traceEvent.TransactionReference;
                yield return Record(cte, traceEvent, farm, packed.LotCode, eventDate, values, Fsma204KeyDataElements.Required(cte));
            }
        }
    }

    private static IEnumerable<Fsma204Record> Shipping(TraceEvent traceEvent, Farm farm, DateOnly eventDate, Context context)
    {
        if (!context.Deliveries.TryGetValue(traceEvent.SourceId, out Delivery? delivery)) yield break;
        // 21 CFR 1.1340(c): shipping a raw agricultural commodity before initial packing is not a
        // shipping CTE; those lines are reported on the harvesting record instead.
        foreach (DeliveryLine line in context.Lines[delivery.Id].Where(x => x.SourceType == TraceObjectType.StorageLot))
        {
            if (!context.StorageLots.TryGetValue(line.SourceId, out StorageLot? lot)) continue;
            var values = Row(Fsma204CriticalTrackingEvent.Shipping);
            LotLine(values, lot, line, context);
            values[RecipientBusinessName] = delivery.Recipient;
            values[RecipientAddress] = delivery.Destination;
            SetLocation(values, EventLocationBusinessName, EventLocationAddress, EventLocationCountry, FarmLocation(farm, context));
            values[EventDate] = Date(eventDate);
            DeliveryReferences(values, delivery);
            yield return Record(Fsma204CriticalTrackingEvent.Shipping, traceEvent, farm, lot.LotCode, eventDate, values,
                Fsma204KeyDataElements.Required(Fsma204CriticalTrackingEvent.Shipping));
        }
    }

    private static IEnumerable<Fsma204Record> Receiving(TraceEvent traceEvent, Farm farm, DateOnly eventDate, Context context)
    {
        if (!context.Deliveries.TryGetValue(traceEvent.SourceId, out Delivery? delivery)) yield break;
        // 21 CFR 1.1345(c): receipt of a raw agricultural commodity before initial packing is not a receiving CTE.
        foreach (DeliveryLine line in context.Lines[delivery.Id].Where(x => x.SourceType == TraceObjectType.StorageLot))
        {
            if (!context.StorageLots.TryGetValue(line.SourceId, out StorageLot? lot)) continue;
            var values = Row(Fsma204CriticalTrackingEvent.Receiving);
            LotLine(values, lot, line, context);
            Location shipper = FarmLocation(farm, context);
            values[PreviousSourceBusinessName] = shipper.Name;
            values[PreviousSourceAddress] = shipper.Address;
            values[EventLocationBusinessName] = delivery.Recipient;
            values[EventLocationAddress] = delivery.Destination;
            values[EventDate] = Date(eventDate);
            DeliveryReferences(values, delivery);
            yield return Record(Fsma204CriticalTrackingEvent.Receiving, traceEvent, farm, lot.LotCode, eventDate, values,
                Fsma204KeyDataElements.Required(Fsma204CriticalTrackingEvent.Receiving));
        }
    }

    private static void HarvestOrigin(Dictionary<string, string?> values, HarvestLot lot, Farm farm, Context context)
    {
        CropZone? zone = context.Zones.GetValueOrDefault(lot.CropZoneId);
        values[Commodity] = zone?.Crop;
        values[Variety] = zone?.Variety;
        values[FarmBusinessName] = farm.Name;
        values[FarmAddress] = context.FarmCoordinates.GetValueOrDefault(farm.Id)
            ?? (zone is null ? null : Coordinates(zone.Boundary.EnvelopeInternal.Centre.Y, zone.Boundary.EnvelopeInternal.Centre.X));
        values[FarmCountry] = farm.CountryCode;
        values[FieldName] = zone is null ? null : context.FieldNames.GetValueOrDefault(zone.FieldId);
        values[HarvestDate] = Date(LocalDate(lot.HarvestedAt, farm));
    }

    private static void LotLine(Dictionary<string, string?> values, StorageLot lot, DeliveryLine line, Context context)
    {
        values[TraceabilityLotCode] = lot.LotCode;
        values[Quantity] = Number(line.EnteredQuantity);
        values[UnitOfMeasure] = line.EnteredUnit;
        SetProduct(values, lot.Crop, lot.Variety);
        if (context.StorageOrigins.TryGetValue(lot.Id, out TraceEvent? origin))
            SetLocation(values, TlcSourceBusinessName, TlcSourceAddress, TlcSourceCountry, EventLocation(origin, context));
    }

    private static void DeliveryReferences(Dictionary<string, string?> values, Delivery delivery)
    {
        values[ReferenceDocumentType] = "Delivery note";
        values[ReferenceDocumentNumber] = delivery.DeliveryNumber;
        AddReference2(values, delivery.TransactionReference);
    }

    private static void AddReference2(Dictionary<string, string?> values, string? transactionReference)
    {
        if (transactionReference is null) return;
        values[ReferenceDocumentType2] = "Transaction reference";
        values[ReferenceDocumentNumber2] = transactionReference;
    }

    private static void SetProduct(Dictionary<string, string?> values, string crop, string? variety)
    {
        values[ProductName] = Describe(crop, variety);
        values[Commodity] = crop;
        values[Variety] = variety;
    }

    private static void SetLocation(Dictionary<string, string?> values, string name, string address, string country, Location location)
    {
        values[name] = location.Name;
        values[address] = location.Address;
        values[country] = location.Country;
    }

    private static Location EventLocation(TraceEvent traceEvent, Context context)
    {
        Farm? farm = context.Farms.GetValueOrDefault(traceEvent.FarmId);
        if (traceEvent.LocationId is { } id && context.Sites.TryGetValue(id, out SiteInfrastructureAsset? site) && site.FarmId == traceEvent.FarmId)
            return new Location(farm is null ? site.Name : $"{farm.Name} - {site.Name}",
                site.Location is { } point ? Coordinates(point.Y, point.X) : context.FarmCoordinates.GetValueOrDefault(traceEvent.FarmId),
                farm?.CountryCode);
        return farm is null ? new Location(null, null, null) : FarmLocation(farm, context);
    }

    private static Location FarmLocation(Farm farm, Context context) =>
        new(farm.Name, context.FarmCoordinates.GetValueOrDefault(farm.Id), farm.CountryCode);

    private static Dictionary<string, string?> Row(Fsma204CriticalTrackingEvent cte)
    {
        var values = Fsma204Columns.All.ToDictionary(x => x, _ => (string?)null);
        values[CriticalTrackingEvent] = Fsma204KeyDataElements.Label(cte);
        return values;
    }

    private static Fsma204Record Record(Fsma204CriticalTrackingEvent cte, TraceEvent traceEvent, Farm farm, string lotReference,
        DateOnly eventDate, Dictionary<string, string?> values, IEnumerable<string> required) =>
        new(cte, farm.Id, traceEvent.Id, lotReference, eventDate, values,
            required.Distinct().Where(column => string.IsNullOrWhiteSpace(values[column])).ToArray());

    private static string Describe(string? crop, string? variety) =>
        string.IsNullOrWhiteSpace(variety) ? crop ?? string.Empty : $"{crop} {variety}";

    internal static DateOnly LocalDate(DateTimeOffset value, Farm farm)
    {
        TimeZoneInfo zone = TimeZoneInfo.TryFindSystemTimeZoneById(farm.TimeZone, out TimeZoneInfo? found) ? found : TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, zone).DateTime);
    }

    private static string Date(DateOnly value) => value.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);
    private static string? Number(decimal? value) => value?.ToString("0.############", CultureInfo.InvariantCulture);
    private static string Coordinates(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{latitude:0.000000}, {longitude:0.000000}");

    private sealed record Location(string? Name, string? Address, string? Country);

    private sealed record Context(Dictionary<Guid, Farm> Farms, Dictionary<Guid, string?> FarmCoordinates,
        ILookup<Guid, TraceEventObject> EventObjects, Dictionary<Guid, Delivery> Deliveries, ILookup<Guid, DeliveryLine> Lines,
        Dictionary<Guid, HarvestLot> HarvestLots, Dictionary<Guid, StorageLot> StorageLots, Dictionary<Guid, CropZone> Zones,
        Dictionary<Guid, string> FieldNames, Dictionary<Guid, Delivery> HarvestDeliveries, Dictionary<Guid, TraceEvent> HarvestPackings,
        Dictionary<Guid, TraceEvent> StorageOrigins, Dictionary<Guid, SiteInfrastructureAsset> Sites);
}
