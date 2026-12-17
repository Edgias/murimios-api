using System.Globalization;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Domain.IntegrationFeed;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;

/// <summary>
/// John Deere Operations Center machinery feeds. One connection (OAuth, one selected organisation) can carry several
/// feeds, each choosing a <c>resource</c> in its configuration:
/// <list type="bullet">
/// <item><c>equipment</c>: machines and implements (Equipment API), full sweep, checkpointed by page offset.</item>
/// <item><c>boundaries</c>: each field's active boundary, one preview per page, checkpointed by the next-page link.</item>
/// <item><c>fieldOperations</c>: completed seeding, application, harvest and tillage per field in a moving date window.</item>
/// <item><c>telemetry</c>: ISO 15143-3 (AEMP 2.0) fleet snapshot: location, engine hours, fuel remaining.</item>
/// </list>
/// Every feed stops at its request budget (<c>maxRequests</c>) and resumes from its checkpoint on the next poll.
/// </summary>
public sealed class JohnDeereMachineryAdapter(JohnDeereApiClient client) : IProviderAdapter
{
    public string ProviderCode => JohnDeereOptions.ProviderCode;
    public IntegrationFeedType FeedType => IntegrationFeedType.Machinery;

    public async Task<ProviderIngestionResult> IngestAsync(ProviderIngestionContext context, CancellationToken cancellationToken)
    {
        Guid connectionId = context.ConnectionId ?? throw new ProviderAdapterException("connection_id_missing", "The ingestion context has no connection.", false);
        JsonElement feed = ProviderJson.Object(context.FeedConfigurationJson, "feed configuration");
        string resource = feed.String("resource") ?? throw new ProviderAdapterException("john_deere_resource_missing",
            "Set the feed configuration 'resource' to equipment, boundaries, fieldOperations or telemetry.", false);
        JohnDeereSession session = await client.OpenAsync(connectionId, feed.Int32("maxRequests", client.Options.MaxRequestsPerRun), cancellationToken);
        JsonElement connection = ProviderJson.Object(session.Access.ConnectionConfigurationJson, "connection configuration");
        string organization = connection.String(ProviderAccountConfiguration.AccountId) ?? throw new ProviderAdapterException(
            "john_deere_organization_missing", "Choose the John Deere organisation for this connection before syncing.", false);
        JsonElement checkpoint = ProviderJson.Object(context.CheckpointJson ?? "{}", "checkpoint");
        (IReadOnlyList<ProviderRecord> records, object next) = resource.ToLowerInvariant() switch
        {
            "equipment" => await EquipmentAsync(session, organization, checkpoint, context.Now, cancellationToken),
            "boundaries" => await BoundariesAsync(session, organization, checkpoint, context.Now, cancellationToken),
            "fieldoperations" => await OperationsAsync(session, organization, feed, checkpoint, context.Now, cancellationToken),
            "telemetry" => await TelemetryAsync(session, checkpoint, cancellationToken),
            _ => throw new ProviderAdapterException("john_deere_resource_invalid", $"Unknown John Deere resource '{resource}'.", false)
        };
        return new ProviderIngestionResult(records, JsonSerializer.Serialize(next), 200, session.Requests, session.RateLimitRemaining, session.RateLimitResetAt);
    }

    private static async Task<(IReadOnlyList<ProviderRecord>, object)> EquipmentAsync(JohnDeereSession session, string organization,
        JsonElement checkpoint, DateTimeOffset now, CancellationToken ct)
    {
        const int pageSize = 100;
        int offset = checkpoint.Int32("pageOffset", 0);
        var records = new List<ProviderRecord>();
        try
        {
            while (true)
            {
                Uri uri = JohnDeereLinks.WithQuery(JohnDeereLinks.Combine(session.Options.EquipmentApiBaseUrl, "equipment"),
                    ("organizationIds", organization), ("itemLimit", pageSize.ToString(CultureInfo.InvariantCulture)),
                    ("pageOffset", offset.ToString(CultureInfo.InvariantCulture)));
                JsonElement page = await session.GetJsonAsync(uri, "equipment list", ct, "application/json");
                JsonElement[] values = JohnDeereLinks.Values(page);
                foreach (JsonElement item in values)
                    if (JohnDeereMapping.Equipment(item) is { } equipment)
                        records.Add(new ProviderRecord($"equipment:{equipment.ExternalId}", now, null, item.GetRawText(), equipment));
                if (values.Length < pageSize) return (records, new { pageOffset = 0 });
                offset += values.Length;
            }
        }
        catch (JohnDeereBudgetExhaustedException) { return (records, new { pageOffset = offset }); }
    }

    private static async Task<(IReadOnlyList<ProviderRecord>, object)> BoundariesAsync(JohnDeereSession session, string organization,
        JsonElement checkpoint, DateTimeOffset now, CancellationToken ct)
    {
        Uri start = JohnDeereLinks.WithQuery(JohnDeereLinks.Combine(session.Options.ApiBaseUrl, $"organizations/{Uri.EscapeDataString(organization)}/fields"),
            ("embed", "activeBoundary"));
        Uri? next = checkpoint.String("next") is { } saved && Uri.TryCreate(saved, UriKind.Absolute, out Uri? resumed) ? resumed : start;
        var records = new List<ProviderRecord>();
        try
        {
            while (next is not null)
            {
                JsonElement page = await session.GetJsonAsync(next, "field boundaries", ct);
                ProviderFieldBoundary[] boundaries = JohnDeereLinks.Values(page).Select(JohnDeereMapping.Boundary).OfType<ProviderFieldBoundary>().ToArray();
                if (boundaries.Length > 0)
                {
                    string key = string.Join(',', boundaries.Select(x => $"{x.ExternalBoundaryId}@{x.ModifiedAt:O}"));
                    records.Add(new ProviderRecord($"boundaries:{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..32]}",
                        now, boundaries.Max(x => x.ModifiedAt), JsonSerializer.Serialize(boundaries), new ProviderFieldBoundarySetValue(boundaries)));
                }
                next = JohnDeereLinks.Link(page, "nextPage") is { } link ? new Uri(link) : null;
            }
            return (records, new { next = (string?)null });
        }
        catch (JohnDeereBudgetExhaustedException) { return (records, new { next = next?.AbsoluteUri }); }
    }

    /// <summary>
    /// Walks the organisation's fields and lists each field's operations in the window [since - lookback, since + window].
    /// The checkpoint keeps the window and the position in the field list, so a budget stop resumes mid-sweep; when the
    /// sweep finishes the window moves forward. Re-reading the lookback catches late uploads and corrections.
    /// </summary>
    private static async Task<(IReadOnlyList<ProviderRecord>, object)> OperationsAsync(JohnDeereSession session, string organization,
        JsonElement feed, JsonElement checkpoint, DateTimeOffset now, CancellationToken ct)
    {
        int lookbackDays = Math.Clamp(feed.Int32("lookbackDays", 3), 0, 60);
        int windowDays = Math.Clamp(feed.Int32("windowDays", 7), 1, 31);
        DateTimeOffset since = DateTimeOffset.TryParse(checkpoint.String("since"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset saved)
            ? saved : now.AddDays(-Math.Clamp(feed.Int32("initialDays", 30), 1, 366));
        DateTimeOffset windowStart = DateTimeOffset.TryParse(checkpoint.String("windowStart"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset ws)
            ? ws : since.AddDays(-lookbackDays);
        DateTimeOffset windowEnd = DateTimeOffset.TryParse(checkpoint.String("windowEnd"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset we)
            ? we : Min(since.AddDays(windowDays), now);
        Uri fieldsStart = JohnDeereLinks.Combine(session.Options.ApiBaseUrl, $"organizations/{Uri.EscapeDataString(organization)}/fields");
        Uri? fieldsPage = checkpoint.String("fieldsPage") is { } page && Uri.TryCreate(page, UriKind.Absolute, out Uri? resumed) ? resumed : fieldsStart;
        int fieldIndex = checkpoint.Int32("fieldIndex", 0);
        var records = new List<ProviderRecord>();
        try
        {
            while (fieldsPage is not null)
            {
                JsonElement fields = await session.GetJsonAsync(fieldsPage, "field list", ct);
                JsonElement[] values = JohnDeereLinks.Values(fields);
                for (; fieldIndex < values.Length; fieldIndex++)
                {
                    JsonElement field = values[fieldIndex];
                    if (JohnDeereMapping.Text(field, "id") is not { } fieldId) continue;
                    string? fieldName = JohnDeereMapping.Text(field, "name");
                    Uri? operations = JohnDeereLinks.WithQuery(JohnDeereLinks.Combine(session.Options.ApiBaseUrl,
                            $"organizations/{Uri.EscapeDataString(organization)}/fields/{Uri.EscapeDataString(fieldId)}/fieldOperations"),
                        ("startDate", Iso(windowStart)), ("endDate", Iso(windowEnd)), ("embed", "measurementTypes"));
                    var fieldRecords = new List<ProviderRecord>();
                    while (operations is not null)
                    {
                        JsonElement list = await session.GetJsonAsync(operations, "field operations", ct);
                        foreach (JsonElement operation in JohnDeereLinks.Values(list))
                        {
                            IReadOnlyList<ProviderEquipmentValue> machines = JohnDeereMapping.EmbeddedMachines(operation);
                            if (machines.Count == 0 && JohnDeereLinks.Link(operation, "fieldOperationMachines") is { } machineLink)
                                machines = JohnDeereLinks.Values(await session.GetJsonAsync(new Uri(machineLink), "operation machines", ct))
                                    .Select(JohnDeereMapping.OperationMachine).OfType<ProviderEquipmentValue>().ToArray();
                            if (JohnDeereMapping.Operation(operation, fieldId, fieldName, machines) is { } value)
                                fieldRecords.Add(new ProviderRecord($"operation:{value.ExternalOperationId}", value.StartedAt, value.ModifiedAt,
                                    operation.GetRawText(), value));
                        }
                        operations = JohnDeereLinks.Link(list, "nextPage") is { } next ? new Uri(next) : null;
                    }
                    // A field's operations are kept only once all of its pages are read, so a budget stop re-reads the field.
                    records.AddRange(fieldRecords);
                }
                fieldsPage = JohnDeereLinks.Link(fields, "nextPage") is { } nextFields ? new Uri(nextFields) : null;
                fieldIndex = 0;
            }
            return (records, new { since = Iso(windowEnd), windowStart = (string?)null, windowEnd = (string?)null, fieldsPage = (string?)null, fieldIndex = 0 });
        }
        catch (JohnDeereBudgetExhaustedException)
        {
            return (records, new { since = Iso(since), windowStart = Iso(windowStart), windowEnd = Iso(windowEnd), fieldsPage = fieldsPage?.AbsoluteUri, fieldIndex });
        }
    }

    private static async Task<(IReadOnlyList<ProviderRecord>, object)> TelemetryAsync(JohnDeereSession session, JsonElement checkpoint, CancellationToken ct)
    {
        Uri? next = checkpoint.String("next") is { } saved && Uri.TryCreate(saved, UriKind.Absolute, out Uri? resumed)
            ? resumed : JohnDeereLinks.Combine(session.Options.AempBaseUrl, "Fleet/1");
        var records = new List<ProviderRecord>();
        try
        {
            while (next is not null)
            {
                JsonElement page = await session.GetJsonAsync(next, "fleet snapshot", ct, "application/json");
                JsonElement fleet = page.ValueKind == JsonValueKind.Object && page.TryGetProperty("Fleet", out JsonElement wrapped) ? wrapped : page;
                JsonElement[] equipment = fleet.ValueKind == JsonValueKind.Object && fleet.TryGetProperty("Equipment", out JsonElement list)
                    && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToArray() : [];
                records.AddRange(equipment.Select(JohnDeereMapping.Telemetry).OfType<ProviderRecord>());
                next = AempNext(fleet);
            }
            return (records, new { next = (string?)null });
        }
        catch (JohnDeereBudgetExhaustedException) { return (records, new { next = next?.AbsoluteUri }); }
    }

    private static Uri? AempNext(JsonElement fleet)
    {
        if (fleet.ValueKind != JsonValueKind.Object || !fleet.TryGetProperty("Links", out JsonElement links) || links.ValueKind != JsonValueKind.Array) return null;
        foreach (JsonElement link in links.EnumerateArray())
            if (link.String("rel") is { } rel && rel.Equals("Next", StringComparison.OrdinalIgnoreCase)
                && Uri.TryCreate(link.String("href"), UriKind.Absolute, out Uri? uri)) return uri;
        return null;
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left < right ? left : right;
    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
