using System.Globalization;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Finance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;
using IntegrationFeedType = global::EdgIQ.MurimiOS.Domain.IntegrationFeed.IntegrationFeedType;

/// <summary>
/// Scheduled pull of QuickBooks Online transactions into accounting import batches (one batch per run and
/// currency) so the existing reconciliation use case can match them. The first run queries transactions
/// dated from the job window start (or the feed's look-back); later runs use change data capture from the
/// checkpoint, falling back to LastUpdatedTime queries when the checkpoint is older than the CDC window or
/// an entity hits the CDC result cap.
/// </summary>
public sealed class QuickBooksAccountingAdapter(QuickBooksApiClient client, IProviderAccessTokenSource tokens,
    IPlatformDbContext db, IOptions<QuickBooksOptions> options) : IProviderAdapter
{
    private const int ChangeDataCaptureCap = 1000;
    private static readonly TimeSpan CheckpointOverlap = TimeSpan.FromMinutes(2);

    public string ProviderCode => QuickBooksOptions.ProviderCode;
    public IntegrationFeedType FeedType => IntegrationFeedType.Accounting;

    public async Task<ProviderIngestionResult> IngestAsync(ProviderIngestionContext context, CancellationToken cancellationToken)
    {
        Guid connectionId = context.ConnectionId ?? await db.IntegrationFeeds.AsNoTracking().Where(x => x.Id == context.FeedId)
            .Select(x => x.ConnectionId).SingleAsync(cancellationToken);
        return await AccountingLedgerSessions.RunAsync(tokens, connectionId, session => PullAsync(session, context, cancellationToken), cancellationToken);
    }

    private async Task<ProviderIngestionResult> PullAsync(AccountingLedgerSession session, ProviderIngestionContext context, CancellationToken cancellationToken)
    {
        QuickBooksCompany company = QuickBooksCompany.From(session.ConnectionConfigurationJson);
        JsonElement connection = ProviderJson.Object(session.ConnectionConfigurationJson, "connection configuration");
        JsonElement feed = ProviderJson.Object(context.FeedConfigurationJson, "feed configuration");
        string[] entities = Entities(feed);
        bool includeMurimiJournals = feed.Boolean("includeMurimiJournals", false);
        int lookbackDays = Math.Clamp(feed.Int32("initialLookbackDays", 90), 1, 3_650);
        string homeCurrency = connection.String("homeCurrency")
            ?? (await client.GetCompanyAsync(session, cancellationToken)).HomeCurrency;

        DateTimeOffset now = context.Now;
        DateTimeOffset? changedSince = Checkpoint(context.CheckpointJson);
        var objects = new Dictionary<string, IReadOnlyList<JsonElement>>(StringComparer.Ordinal);
        int requests = 0;
        if (changedSince is { } since && now - since <= TimeSpan.FromDays(options.Value.ChangeDataCaptureDays))
        {
            QuickBooksChangeSet changes = await client.ChangesSinceAsync(session, entities, since, cancellationToken); requests++;
            foreach (string entity in entities)
            {
                IReadOnlyList<JsonElement> changed = changes.Entities[entity];
                if (changed.Count < ChangeDataCaptureCap) { objects[entity] = changed; continue; }
                objects[entity] = await client.QueryAsync(session, entity, UpdatedSince(entity, since), $"{Operation(entity)}.query", cancellationToken);
                requests++;
            }
        }
        else
        {
            foreach (string entity in entities)
            {
                string statement = changedSince is { } stale ? UpdatedSince(entity, stale)
                    : Dated(entity, DateOnly.FromDateTime((context.WindowStart ?? now.AddDays(-lookbackDays)).UtcDateTime),
                        context.WindowEnd is { } end ? DateOnly.FromDateTime(end.UtcDateTime) : null);
                objects[entity] = await client.QueryAsync(session, entity, statement, $"{Operation(entity)}.query", cancellationToken);
                requests++;
            }
        }

        IReadOnlyDictionary<string, string> classifications = new Dictionary<string, string>(StringComparer.Ordinal);
        if (objects.TryGetValue("JournalEntry", out IReadOnlyList<JsonElement>? journals) && journals.Count > 0)
        {
            classifications = (await client.ListAccountsAsync(session, cancellationToken))
                .ToDictionary(x => x.Id, x => x.Classification, StringComparer.Ordinal);
            requests++;
        }
        QuickBooksStatementMapper.MappedLine[] lines = objects
            .SelectMany(pair => pair.Value.SelectMany(item => QuickBooksStatementMapper.Map(pair.Key, item, homeCurrency, classifications, includeMurimiJournals)))
            .GroupBy(x => x.Line.ExternalLineId, StringComparer.Ordinal).Select(x => x.First()).ToArray();
        ProviderRecord[] records = lines.GroupBy(x => x.Currency, StringComparer.Ordinal).OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(group => Batch(company.RealmId, context.JobId, group.Key, group.Select(x => x.Line).OrderBy(x => x.OccurredAt)
                .ThenBy(x => x.ExternalLineId, StringComparer.Ordinal).ToArray(), now)).ToArray();
        string checkpoint = JsonSerializer.Serialize(new
        {
            changedSince = (now - CheckpointOverlap).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            realmId = company.RealmId
        });
        return new ProviderIngestionResult(records, checkpoint, 200, Math.Max(1, requests), null, null);
    }

    /// <summary>Batch ids are stable per job and currency, so a retried job cannot import the same run twice.</summary>
    private static ProviderRecord Batch(string realmId, Guid jobId, string currency, AccountingLineValue[] lines, DateTimeOffset now)
    {
        string id = $"qbo:{realmId}:{jobId:N}:{currency}";
        DateOnly start = DateOnly.FromDateTime(lines.Min(x => x.OccurredAt).UtcDateTime);
        DateOnly end = DateOnly.FromDateTime(lines.Max(x => x.OccurredAt).UtcDateTime);
        string payload = JsonSerializer.Serialize(new { batchId = id, realmId, currency, statementStart = start, statementEnd = end,
            lines = lines.Select(x => new { x.ExternalLineId, x.OccurredAt, x.EntryType, x.Amount, x.AccountCode, x.Reference, x.Description }) });
        return new ProviderRecord(id, now, null, payload, new AccountingBatchValue(id, start, end, currency, lines));
    }

    private static string[] Entities(JsonElement feed)
    {
        if (!feed.TryGetProperty("entities", out JsonElement configured) || configured.ValueKind != JsonValueKind.Array)
            return QuickBooksStatementMapper.DefaultEntities;
        string[] requested = configured.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
        string[] unknown = requested.Where(x => !QuickBooksStatementMapper.SupportedEntities.Contains(x, StringComparer.Ordinal)).ToArray();
        if (requested.Length == 0 || unknown.Length > 0)
            throw new ProviderAdapterException("quickbooks_entities_invalid",
                $"Feed 'entities' must list some of: {string.Join(", ", QuickBooksStatementMapper.SupportedEntities)}.", false);
        return requested.Distinct(StringComparer.Ordinal).ToArray();
    }

    private static DateTimeOffset? Checkpoint(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        string? value = ProviderJson.Object(json, "checkpoint").String("changedSince");
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset result)
            ? result.ToUniversalTime() : null;
    }

    private static string UpdatedSince(string entity, DateTimeOffset since) =>
        $"select * from {entity} where MetaData.LastUpdatedTime >= '{since.ToUniversalTime():yyyy-MM-dd'T'HH:mm:ss'Z'}' orderby MetaData.LastUpdatedTime";

    private static string Dated(string entity, DateOnly from, DateOnly? to) =>
        $"select * from {entity} where TxnDate >= '{from:yyyy-MM-dd}'" + (to is { } end ? $" and TxnDate <= '{end:yyyy-MM-dd}'" : string.Empty)
        + " orderby MetaData.LastUpdatedTime";

    private static string Operation(string entity) => entity.ToLowerInvariant();
}
