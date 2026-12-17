using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Machinery;
using EdgIQ.MurimiOS.Domain.IntegrationFeed;
using EdgIQ.MurimiOS.Infrastructure.Integrations.Machinery;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;

/// <summary>
/// CNH FieldOps machinery feeds (Case IH, New Holland, STEYR). One connection (OAuth, one selected company) can carry
/// several feeds, each choosing a <c>resource</c> in its configuration:
/// <list type="bullet">
/// <item><c>equipment</c>: the company's vehicles from <c>GET /equipment</c>, matched by VIN.</item>
/// <item><c>boundaries</c>: growers, farms and fields, then each field's boundaries as GeoJSON; one preview per field, checkpointed by position.</item>
/// <item><c>fieldOperations</c>: <c>operationsByVehicle</c> for the company in a moving date window; ISOXML operation files are read for area and totals.</item>
/// <item><c>telemetry</c>: ISO 15143-3 fleet snapshot (XML) through the shared <see cref="Iso15143TelemetryMapper"/>.</item>
/// </list>
/// Every feed stops at its request budget (<c>maxRequests</c>) and resumes from its checkpoint on the next poll.
/// </summary>
public sealed class CnhMachineryAdapter(CnhApiClient client) : IProviderAdapter
{
    private const int OperationPageSize = 100;

    public string ProviderCode => CnhOptions.ProviderCode;
    public IntegrationFeedType FeedType => IntegrationFeedType.Machinery;

    public async Task<ProviderIngestionResult> IngestAsync(ProviderIngestionContext context, CancellationToken cancellationToken)
    {
        Guid connectionId = context.ConnectionId ?? throw new ProviderAdapterException("connection_id_missing", "The ingestion context has no connection.", false);
        JsonElement feed = ProviderJson.Object(context.FeedConfigurationJson, "feed configuration");
        string resource = feed.String("resource") ?? throw new ProviderAdapterException("cnh_resource_missing",
            "Set the feed configuration 'resource' to equipment, boundaries, fieldOperations or telemetry.", false);
        CnhSession session = await client.OpenAsync(connectionId, feed.Int32("maxRequests", client.Options.MaxRequestsPerRun), cancellationToken);
        JsonElement connection = ProviderJson.Object(session.Access.ConnectionConfigurationJson, "connection configuration");
        string company = connection.String(ProviderAccountConfiguration.AccountId) ?? throw new ProviderAdapterException(
            "cnh_company_missing", "Choose the CNH FieldOps company for this connection before syncing.", false);
        JsonElement checkpoint = ProviderJson.Object(context.CheckpointJson ?? "{}", "checkpoint");
        (IReadOnlyList<ProviderRecord> records, object next) = resource.ToLowerInvariant() switch
        {
            "equipment" => await EquipmentAsync(session, company, context.Now, cancellationToken),
            "boundaries" => await BoundariesAsync(session, company, checkpoint, context.Now, cancellationToken),
            "fieldoperations" => await OperationsAsync(session, company, feed, checkpoint, context.Now, cancellationToken),
            "telemetry" => await TelemetryAsync(session, checkpoint, cancellationToken),
            _ => throw new ProviderAdapterException("cnh_resource_invalid", $"Unknown CNH FieldOps resource '{resource}'.", false)
        };
        return new ProviderIngestionResult(records, JsonSerializer.Serialize(next), 200, session.Requests, null, null);
    }

    private static async Task<(IReadOnlyList<ProviderRecord>, object)> EquipmentAsync(CnhSession session, string company, DateTimeOffset now,
        CancellationToken ct)
    {
        try
        {
            JsonElement page = await session.GetJsonAsync(session.Url("equipment"), "equipment list", ct);
            var records = new List<ProviderRecord>();
            foreach (JsonElement item in CnhMapping.Items(page, "equipment"))
            {
                // The list covers every company the user can see; keep the selected company's vehicles.
                if (CnhMapping.Text(item, "companyId") is { } owner && !owner.Equals(company, StringComparison.OrdinalIgnoreCase)) continue;
                if (CnhMapping.Equipment(item) is { } equipment)
                    records.Add(new ProviderRecord($"equipment:{equipment.ExternalId}", now, null, item.GetRawText(), equipment));
            }
            return (records, new { });
        }
        catch (CnhBudgetExhaustedException) { return ([], new { }); }
    }

    /// <summary>
    /// Walks growers, farms and fields (none of which CNH pages) and reads each field's boundaries. The checkpoint
    /// keeps the grower, farm and field position, so a budget stop resumes at the field it was reading.
    /// </summary>
    private static async Task<(IReadOnlyList<ProviderRecord>, object)> BoundariesAsync(CnhSession session, string company, JsonElement checkpoint,
        DateTimeOffset now, CancellationToken ct)
    {
        string root = $"companies/{Uri.EscapeDataString(company)}";
        int growerIndex = checkpoint.Int32("growerIndex", 0), farmIndex = checkpoint.Int32("farmIndex", 0), fieldIndex = checkpoint.Int32("fieldIndex", 0);
        var records = new List<ProviderRecord>();
        try
        {
            JsonElement[] growers = CnhMapping.Items(await session.GetJsonAsync(session.Url($"{root}/growers"), "grower list", ct), "growers");
            for (; growerIndex < growers.Length; growerIndex++, farmIndex = 0)
            {
                if (CnhMapping.Text(growers[growerIndex], "id") is not { } growerId) continue;
                JsonElement[] farms = CnhMapping.Items(await session.GetJsonAsync(
                    session.Url($"{root}/growers/{Uri.EscapeDataString(growerId)}/farms"), "farm list", ct), "farms");
                for (; farmIndex < farms.Length; farmIndex++, fieldIndex = 0)
                {
                    if (CnhMapping.Text(farms[farmIndex], "id") is not { } farmId) continue;
                    JsonElement[] fields = CnhMapping.Items(await session.GetJsonAsync(
                        session.Url($"{root}/farms/{Uri.EscapeDataString(farmId)}/fields"), "field list", ct), "fields");
                    for (; fieldIndex < fields.Length; fieldIndex++)
                    {
                        if (CnhMapping.Text(fields[fieldIndex], "id") is not { } fieldId) continue;
                        string fieldName = CnhMapping.Text(fields[fieldIndex], "name") ?? fieldId;
                        JsonElement[] listed = CnhMapping.Items(await session.GetJsonAsync(
                            session.Url($"{root}/fields/{Uri.EscapeDataString(fieldId)}/boundaries"), "boundary list", ct), "boundaries");
                        var details = new List<JsonElement>();
                        foreach (JsonElement boundary in listed)
                            if (CnhMapping.Text(boundary, "id") is { } boundaryId)
                                details.Add(await session.GetJsonAsync(session.Url($"{root}/boundaries/{Uri.EscapeDataString(boundaryId)}"), "boundary", ct));
                        if (CnhMapping.Boundary(fieldId, fieldName, details) is { } mapped)
                        {
                            string key = $"{mapped.ExternalBoundaryId}@{mapped.ModifiedAt:O}";
                            records.Add(new ProviderRecord($"boundaries:{fieldId}:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16]}",
                                now, mapped.ModifiedAt, JsonSerializer.Serialize(details), new ProviderFieldBoundarySetValue([mapped])));
                        }
                    }
                }
            }
            return (records, new { growerIndex = 0, farmIndex = 0, fieldIndex = 0 });
        }
        catch (CnhBudgetExhaustedException) { return (records, new { growerIndex, farmIndex, fieldIndex }); }
    }

    /// <summary>
    /// Lists the company's operations in the window [since - lookback, since + window], page by page. A page's
    /// operations are kept only once the whole page (including file downloads) is read, so a budget stop re-reads
    /// that page. When the window is done it moves forward; re-reading the lookback catches late uploads and edits.
    /// </summary>
    private static async Task<(IReadOnlyList<ProviderRecord>, object)> OperationsAsync(CnhSession session, string company, JsonElement feed,
        JsonElement checkpoint, DateTimeOffset now, CancellationToken ct)
    {
        int lookbackDays = Math.Clamp(feed.Int32("lookbackDays", 3), 0, 60);
        int windowDays = Math.Clamp(feed.Int32("windowDays", 7), 1, 31);
        bool readFiles = feed.Boolean("readFiles", true);
        DateTimeOffset since = Parse(checkpoint.String("since")) ?? now.AddDays(-Math.Clamp(feed.Int32("initialDays", 30), 1, 366));
        DateTimeOffset windowStart = Parse(checkpoint.String("windowStart")) ?? since.AddDays(-lookbackDays);
        DateTimeOffset windowEnd = Parse(checkpoint.String("windowEnd")) ?? (since.AddDays(windowDays) < now ? since.AddDays(windowDays) : now);
        int page = Math.Max(1, checkpoint.Int32("page", 1));
        var records = new List<ProviderRecord>();
        try
        {
            while (true)
            {
                Uri uri = CnhSession.WithQuery(session.Url($"companies/{Uri.EscapeDataString(company)}/operationsByVehicle"),
                    ("startDate", CnhSession.Iso(windowStart)), ("endDate", CnhSession.Iso(windowEnd)),
                    ("pageNumber", page.ToString(CultureInfo.InvariantCulture)), ("pageSize", OperationPageSize.ToString(CultureInfo.InvariantCulture)));
                JsonElement list = await session.GetJsonAsync(uri, "operations", ct);
                JsonElement[] operations = CnhMapping.Items(list, "operationsByVehicles");
                var pageRecords = new List<ProviderRecord>();
                foreach (JsonElement operation in operations)
                {
                    (IsoXmlOperationTotals? totals, string[] warnings) = readFiles
                        ? await TotalsAsync(session, company, operation, ct) : (null, ["Operation files were not read (feed readFiles is false)."]);
                    if (CnhMapping.Operation(operation, totals, warnings) is { } value)
                        pageRecords.Add(new ProviderRecord($"operation:{value.ExternalOperationId}", value.StartedAt, value.ModifiedAt,
                            operation.GetRawText(), value));
                }
                records.AddRange(pageRecords);
                if (!HasNextPage(list, page, operations.Length)) break;
                page++;
            }
            return (records, new { since = CnhSession.Iso(windowEnd), windowStart = (string?)null, windowEnd = (string?)null, page = 1 });
        }
        catch (CnhBudgetExhaustedException)
        {
            return (records, new { since = CnhSession.Iso(since), windowStart = CnhSession.Iso(windowStart), windowEnd = CnhSession.Iso(windowEnd), page });
        }
    }

    /// <summary>Reads area and product totals from an ISOXML operation file. CN1 files are CNH's own format and are not read.</summary>
    private static async Task<(IsoXmlOperationTotals?, string[])> TotalsAsync(CnhSession session, string company, JsonElement operation, CancellationToken ct)
    {
        string? format = CnhMapping.Text(operation, "fileFormat");
        if (CnhMapping.Text(operation, "fileId") is not { } fileId) return (null, ["CNH reported no file for this operation, so area and totals are unknown."]);
        if (!string.Equals(format, "ISOXML", StringComparison.OrdinalIgnoreCase))
            return (null, [$"The operation file is in CNH's {format ?? "unknown"} format, which is not read; only the time, field and vehicle were staged."]);
        byte[] content;
        try
        {
            content = await session.GetBytesAsync(session.Url($"companies/{Uri.EscapeDataString(company)}/files/{Uri.EscapeDataString(fileId)}/download"),
                "operation file", ct);
        }
        catch (CnhResponseTooLargeException) { return (null, ["The operation file is larger than the configured limit and was not read."]); }
        catch (ProviderAdapterException exception) when (!exception.Retriable)
        {
            return (null, [$"The operation file could not be downloaded ({exception.Code})."]);
        }
        try
        {
            bool harvest = CnhMapping.OperationType(CnhMapping.Text(operation, "operationType")) == "Harvest";
            return (IsoXmlOperationSummary.Summarise(content, harvest), []);
        }
        catch (IsoXmlParseException exception) { return (null, [$"The operation's ISOXML file could not be read ({exception.Code})."]); }
    }

    private static bool HasNextPage(JsonElement list, int page, int count)
    {
        if (CnhMapping.Link(list, "next") is not null) return true;
        if (list.ValueKind == JsonValueKind.Object && list.TryGetProperty("pagination", out JsonElement pagination))
        {
            JsonElement meta = pagination.ValueKind == JsonValueKind.Array && pagination.GetArrayLength() > 0 ? pagination[0] : pagination;
            if (meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("totalPageCount", out JsonElement total) && total.TryGetInt32(out int pages))
                return page < pages;
        }
        return count >= OperationPageSize;
    }

    private static async Task<(IReadOnlyList<ProviderRecord>, object)> TelemetryAsync(CnhSession session, JsonElement checkpoint, CancellationToken ct)
    {
        Uri? next = checkpoint.String("next") is { } saved && Uri.TryCreate(saved, UriKind.Absolute, out Uri? resumed) ? resumed : session.Url("Fleet/1");
        var records = new List<ProviderRecord>();
        try
        {
            while (next is not null)
            {
                Iso15143FleetPage page = Iso15143FleetReader.Read(await session.GetTextAsync(next, "application/xml, application/json;q=0.9", "fleet snapshot", ct));
                // CNH equipment is linked by VIN, so the VIN is also the telemetry's provider equipment id.
                records.AddRange(page.Equipment.Select(entry => Iso15143TelemetryMapper.ToRecord(entry, (entry.Vin ?? entry.Serial)?.ToUpperInvariant()))
                    .OfType<ProviderRecord>());
                next = page.NextHref is { } href && session.Url(href) is { } link && link != next ? link : null;
            }
            return (records, new { next = (string?)null });
        }
        catch (CnhBudgetExhaustedException) { return (records, new { next = next?.AbsoluteUri }); }
    }

    private static DateTimeOffset? Parse(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset value) ? value : null;
}
