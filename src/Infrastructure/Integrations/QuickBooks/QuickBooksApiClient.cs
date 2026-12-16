using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;

/// <summary>
/// QuickBooks Online Accounting API v3 client. Every call is logged with the company (realm) id and the
/// operation, never with tokens or response bodies. HTTP 429 and 5xx responses are retried with
/// exponential backoff (honouring Retry-After); creates carry a requestid so a retry cannot duplicate.
/// </summary>
public sealed class QuickBooksApiClient(HttpClient httpClient, IOptions<QuickBooksOptions> options, TimeProvider clock,
    ILogger<QuickBooksApiClient> logger) : IAccountingLedgerClient
{
    public string ProviderCode => QuickBooksOptions.ProviderCode;

    public async Task<AccountingCompanyProfile> GetCompanyAsync(AccountingLedgerSession session, CancellationToken cancellationToken)
    {
        QuickBooksCompany company = QuickBooksCompany.From(session.ConnectionConfigurationJson);
        using JsonDocument info = await SendAsync(session, company, HttpMethod.Get,
            $"companyinfo/{Uri.EscapeDataString(company.RealmId)}", null, null, "companyinfo.read", cancellationToken);
        using JsonDocument preferences = await SendAsync(session, company, HttpMethod.Get, "preferences", null, null,
            "preferences.read", cancellationToken);
        string name = info.RootElement.Child("CompanyInfo")?.String("CompanyName") ?? company.RealmId;
        JsonElement? currency = preferences.RootElement.Child("Preferences")?.Child("CurrencyPrefs");
        string home = currency?.Child("HomeCurrency")?.String("value")
            ?? throw new ProviderAdapterException("quickbooks_home_currency_missing", "QuickBooks did not report the company home currency.", false);
        bool multi = currency?.Child("MultiCurrencyEnabled") is { ValueKind: JsonValueKind.True };
        return new AccountingCompanyProfile(name, home.ToUpperInvariant(), multi);
    }

    public async Task<IReadOnlyList<AccountingLedgerAccount>> ListAccountsAsync(AccountingLedgerSession session, CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> accounts = await QueryAsync(session, "Account", "select * from Account", "account.query", cancellationToken);
        return accounts.Select(ToAccount).OrderBy(x => x.Classification, StringComparer.Ordinal)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<AccountingJournalReceipt?> FindJournalAsync(AccountingLedgerSession session, string journalNumber, CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> found = await QueryAsync(session, "JournalEntry",
            $"select * from JournalEntry where DocNumber = '{Escape(journalNumber)}'", "journalentry.find", cancellationToken);
        return found.Count == 0 ? null : ToReceipt(found[0], journalNumber);
    }

    public async Task<AccountingJournalReceipt> CreateJournalAsync(AccountingLedgerSession session, AccountingJournalDraft draft, CancellationToken cancellationToken)
    {
        QuickBooksCompany company = QuickBooksCompany.From(session.ConnectionConfigurationJson);
        var body = new Dictionary<string, object?>
        {
            ["DocNumber"] = draft.JournalNumber,
            ["TxnDate"] = draft.TransactionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["PrivateNote"] = draft.Memo.Length <= 4000 ? draft.Memo : draft.Memo[..4000],
            ["Line"] = draft.Lines.Select((line, index) => new Dictionary<string, object?>
            {
                ["Id"] = (index + 1).ToString(CultureInfo.InvariantCulture),
                ["Description"] = line.Description.Length <= 4000 ? line.Description : line.Description[..4000],
                ["Amount"] = line.Amount,
                ["DetailType"] = "JournalEntryLineDetail",
                ["JournalEntryLineDetail"] = new Dictionary<string, object?>
                {
                    ["PostingType"] = line.Side == AccountingJournalSide.Debit ? "Debit" : "Credit",
                    ["AccountRef"] = new { value = line.AccountId }
                }
            }).ToArray()
        };
        if (draft.SendCurrency) body["CurrencyRef"] = new { value = draft.Currency };
        using JsonDocument created = await SendAsync(session, company, HttpMethod.Post, "journalentry",
            JsonSerializer.Serialize(body), draft.IdempotencyKey, "journalentry.create", cancellationToken);
        JsonElement journal = created.RootElement.Child("JournalEntry")
            ?? throw new ProviderAdapterException("quickbooks_response_invalid", "QuickBooks did not return the created journal entry.", true);
        return ToReceipt(journal, draft.JournalNumber);
    }

    /// <summary>Runs a query and follows STARTPOSITION/MAXRESULTS pages until a short page.</summary>
    internal async Task<IReadOnlyList<JsonElement>> QueryAsync(AccountingLedgerSession session, string entity, string statement,
        string operation, CancellationToken cancellationToken)
    {
        QuickBooksCompany company = QuickBooksCompany.From(session.ConnectionConfigurationJson);
        int pageSize = options.Value.PageSize; var results = new List<JsonElement>();
        for (int start = 1; ; start += pageSize)
        {
            string query = $"{statement} startposition {start} maxresults {pageSize}";
            using JsonDocument page = await SendAsync(session, company, HttpMethod.Get,
                $"query?query={Uri.EscapeDataString(query)}", null, null, operation, cancellationToken);
            JsonElement? response = page.RootElement.Child("QueryResponse");
            JsonElement[] items = response?.Child(entity) is { ValueKind: JsonValueKind.Array } array
                ? array.EnumerateArray().Select(x => x.Clone()).ToArray() : [];
            results.AddRange(items);
            if (items.Length < pageSize) return results;
        }
    }

    /// <summary>Change data capture: objects of the given types changed since the timestamp (at most 30 days back).</summary>
    internal async Task<QuickBooksChangeSet> ChangesSinceAsync(AccountingLedgerSession session, IReadOnlyList<string> entities,
        DateTimeOffset changedSince, CancellationToken cancellationToken)
    {
        QuickBooksCompany company = QuickBooksCompany.From(session.ConnectionConfigurationJson);
        string since = changedSince.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        using JsonDocument document = await SendAsync(session, company, HttpMethod.Get,
            $"cdc?entities={Uri.EscapeDataString(string.Join(',', entities))}&changedSince={Uri.EscapeDataString(since)}",
            null, null, "cdc.read", cancellationToken);
        var result = entities.ToDictionary(x => x, _ => new List<JsonElement>(), StringComparer.Ordinal);
        if (document.RootElement.Child("CDCResponse") is { ValueKind: JsonValueKind.Array } cdc)
            foreach (JsonElement block in cdc.EnumerateArray())
                if (block.Child("QueryResponse") is { ValueKind: JsonValueKind.Array } responses)
                    foreach (JsonElement response in responses.EnumerateArray())
                        foreach (string entity in entities)
                            if (response.Child(entity) is { ValueKind: JsonValueKind.Array } items)
                                result[entity].AddRange(items.EnumerateArray().Select(x => x.Clone()));
        return new QuickBooksChangeSet(result.ToDictionary(x => x.Key, x => (IReadOnlyList<JsonElement>)x.Value, StringComparer.Ordinal));
    }

    private async Task<JsonDocument> SendAsync(AccountingLedgerSession session, QuickBooksCompany company, HttpMethod method,
        string relative, string? jsonBody, string? requestId, string operation, CancellationToken cancellationToken)
    {
        QuickBooksOptions settings = options.Value;
        Uri baseUri = company.Sandbox ? settings.SandboxBaseUrl : settings.ProductionBaseUrl;
        string separator = relative.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        string path = $"v3/company/{Uri.EscapeDataString(company.RealmId)}/{relative}{separator}minorversion={settings.MinorVersion}";
        if (requestId is not null) path += $"&requestid={Uri.EscapeDataString(requestId)}";
        var uri = new Uri(baseUri, path);
        for (int attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (jsonBody is not null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
            long started = Stopwatch.GetTimestamp();
            using HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            int status = (int)response.StatusCode;
            string? intuitTid = response.Headers.TryGetValues("intuit_tid", out IEnumerable<string>? tids) ? tids.FirstOrDefault() : null;
            logger.LogInformation("QuickBooks {Operation} for realm {RealmId} returned {StatusCode} on attempt {Attempt} in {ElapsedMs} ms (intuit_tid {IntuitTid}).",
                operation, company.RealmId, status, attempt, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, intuitTid);
            if (response.IsSuccessStatusCode)
            {
                try { return JsonDocument.Parse(body); }
                catch (JsonException exception)
                {
                    throw new ProviderAdapterException("quickbooks_response_invalid", $"QuickBooks {operation} returned invalid JSON.", true, status, exception);
                }
            }
            bool transient = response.StatusCode == HttpStatusCode.TooManyRequests || status >= 500;
            if (transient && attempt <= settings.MaximumRetries)
            {
                TimeSpan delay = RetryDelay(response, attempt, settings);
                logger.LogWarning("QuickBooks {Operation} for realm {RealmId} was throttled or unavailable ({StatusCode}); retrying in {DelayMs} ms.",
                    operation, company.RealmId, status, (long)delay.TotalMilliseconds);
                await Task.Delay(delay, clock, cancellationToken);
                continue;
            }
            throw Failure(operation, response.StatusCode, body);
        }
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt, QuickBooksOptions settings)
    {
        TimeSpan? retryAfter = response.Headers.RetryAfter?.Delta;
        if (retryAfter is null && response.Headers.RetryAfter?.Date is { } date) retryAfter = date - DateTimeOffset.UtcNow;
        TimeSpan exponential = TimeSpan.FromTicks(settings.RetryBaseDelay.Ticks * (1L << Math.Min(attempt - 1, 10)));
        TimeSpan delay = retryAfter is { } value && value > exponential ? value : exponential;
        return delay > settings.MaximumRetryDelay ? settings.MaximumRetryDelay : delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    private static ProviderAdapterException Failure(string operation, HttpStatusCode status, string body)
    {
        string detail = FaultMessage(body);
        int code = (int)status;
        return status switch
        {
            HttpStatusCode.Unauthorized => new ProviderAdapterException("quickbooks_unauthorized",
                $"QuickBooks rejected the access token for {operation}.", true, code),
            HttpStatusCode.Forbidden => new ProviderAdapterException("quickbooks_forbidden",
                $"QuickBooks refused {operation}: {detail}", false, code),
            HttpStatusCode.TooManyRequests => new ProviderAdapterException("quickbooks_rate_limited",
                $"QuickBooks throttled {operation}; it will be retried later.", true, code),
            _ when code >= 500 => new ProviderAdapterException("quickbooks_unavailable",
                $"QuickBooks returned {code} for {operation}.", true, code),
            _ => new ProviderAdapterException("quickbooks_request_rejected", $"QuickBooks rejected {operation} ({code}): {detail}", false, code)
        };
    }

    /// <summary>Extracts Intuit's fault text, never the raw body (which could echo request content).</summary>
    private static string FaultMessage(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            JsonElement? fault = document.RootElement.Child("Fault") ?? document.RootElement.Child("fault");
            JsonElement? error = fault?.Child("Error") ?? fault?.Child("error");
            if (error is { ValueKind: JsonValueKind.Array } errors && errors.GetArrayLength() > 0)
            {
                JsonElement first = errors[0];
                string text = string.Join(": ", new[] { first.String("Message") ?? first.String("message"), first.String("Detail") ?? first.String("detail") }
                    .Where(x => !string.IsNullOrWhiteSpace(x)));
                return text.Length > 500 ? text[..500] : text;
            }
        }
        catch (JsonException) { }
        return "no fault detail";
    }

    private static AccountingLedgerAccount ToAccount(JsonElement account) => new(
        account.String("Id") ?? throw new ProviderAdapterException("quickbooks_response_invalid", "An account has no id.", false),
        account.String("FullyQualifiedName") ?? account.String("Name") ?? "Unnamed account",
        account.String("AcctNum"), account.String("Classification") ?? "Unknown", account.String("AccountType") ?? "Unknown",
        account.Child("CurrencyRef")?.String("value"), account.Child("Active") is not { ValueKind: JsonValueKind.False });

    private static AccountingJournalReceipt ToReceipt(JsonElement journal, string fallbackNumber) => new(
        journal.String("Id") ?? throw new ProviderAdapterException("quickbooks_response_invalid", "A journal entry has no id.", false),
        journal.String("DocNumber") ?? fallbackNumber,
        journal.TryGetProperty("TotalAmt", out JsonElement total) && total.TryGetDecimal(out decimal amount) ? amount : 0m,
        journal.Child("CurrencyRef")?.String("value"));

    internal static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);
}

internal sealed record QuickBooksChangeSet(IReadOnlyDictionary<string, IReadOnlyList<JsonElement>> Entities);

/// <summary>The company a connection is bound to, read from the connection configuration written at authorisation.</summary>
internal sealed record QuickBooksCompany(string RealmId, bool Sandbox)
{
    public static QuickBooksCompany From(string configurationJson)
    {
        JsonElement configuration = ProviderJson.Object(configurationJson, "QuickBooks connection configuration");
        string realm = configuration.String("realmId")?.Trim() ?? string.Empty;
        if (realm.Length is 0 or > 40 || !realm.All(char.IsAsciiDigit))
            throw new ProviderAdapterException("quickbooks_realm_missing", "The QuickBooks connection has no company (realmId); reconnect it.", false);
        string environment = configuration.String("environment") ?? "production";
        return new QuickBooksCompany(realm, environment.Equals("sandbox", StringComparison.OrdinalIgnoreCase));
    }
}

internal static class QuickBooksJson
{
    public static JsonElement? Child(this JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out JsonElement child) ? child : null;
}
