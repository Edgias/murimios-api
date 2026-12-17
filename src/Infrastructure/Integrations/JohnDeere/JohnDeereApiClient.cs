using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;

/// <summary>
/// HTTP access to John Deere APIs for one connection. Adds the bearer token from the shared OAuth token source,
/// refreshes once on 401, honours a short Retry-After on 429 and otherwise fails the job as retriable, enforces a
/// per-job request budget, and only follows links on Deere hosts so the token never leaves Deere.
/// Logs carry the connection, operation and status only; never tokens or payloads.
/// </summary>
public sealed class JohnDeereApiClient(HttpClient httpClient, IProviderAccessTokenSource tokens, IOptions<JohnDeereOptions> options,
    ILogger<JohnDeereApiClient> logger)
{
    public const string AxiomJson = "application/vnd.deere.axiom.v3+json";

    public async Task<JohnDeereSession> OpenAsync(Guid connectionId, int budget, CancellationToken cancellationToken)
    {
        OAuthAccess access = await tokens.GetAccessAsync(connectionId, cancellationToken);
        return new JohnDeereSession(this, connectionId, access, Math.Clamp(budget, 1, 500));
    }

    internal JohnDeereOptions Options => options.Value;

    internal async Task<(HttpStatusCode Status, string Body, HttpResponseHeaders Headers)> SendAsync(JohnDeereSession session, HttpMethod method,
        Uri uri, string accept, HttpContent? content, string operation, CancellationToken cancellationToken)
    {
        if (!IsDeereHost(uri)) throw new ProviderAdapterException("john_deere_link_untrusted", $"Refusing to follow a link to {uri.Host}.", false);
        bool refreshed = false, waited = false;
        while (true)
        {
            if (!session.TryUseRequest())
                throw new JohnDeereBudgetExhaustedException();
            using var request = new HttpRequestMessage(method, uri) { Content = content is null ? null : await CloneAsync(content, cancellationToken) };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Access.AccessToken);
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            session.Observe(response);
            logger.LogDebug("John Deere {Operation} for connection {ConnectionId} returned {StatusCode}.", operation, session.ConnectionId, (int)response.StatusCode);
            if (response.StatusCode == HttpStatusCode.Unauthorized && !refreshed)
            {
                refreshed = true;
                session.Access = await tokens.RefreshAfterUnauthorizedAsync(session.ConnectionId, session.Access.AccessToken, cancellationToken);
                continue;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                TimeSpan? retryAfter = RetryAfter(response);
                if (!waited && retryAfter is { } delay && delay <= TimeSpan.FromSeconds(Options.MaxInlineRetryAfterSeconds))
                {
                    waited = true;
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }
                logger.LogWarning("John Deere throttled {Operation} for connection {ConnectionId}; retry after {RetryAfter}.",
                    operation, session.ConnectionId, retryAfter);
                throw new ProviderAdapterException("john_deere_rate_limited",
                    $"John Deere rate limit reached during {operation}; the job will retry{(retryAfter is { } wait ? $" after {wait.TotalSeconds:0} s or later" : " later")}.",
                    true, 429);
            }
            if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, operation);
            return (response.StatusCode, body, response.Headers);
        }
    }

    internal bool IsDeereHost(Uri uri) => uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("deere.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".deere.com", StringComparison.OrdinalIgnoreCase)
            || new[] { Options.ApiBaseUrl, Options.EquipmentApiBaseUrl, Options.AempBaseUrl }
                .Any(value => Uri.TryCreate(value, UriKind.Absolute, out Uri? configured) && configured.Host.Equals(uri.Host, StringComparison.OrdinalIgnoreCase)));

    private static async Task<HttpContent> CloneAsync(HttpContent content, CancellationToken cancellationToken)
    {
        byte[] bytes = await content.ReadAsByteArrayAsync(cancellationToken);
        var clone = new ByteArrayContent(bytes);
        foreach (var header in content.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        return clone;
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta) return delta;
        if (response.Headers.RetryAfter?.Date is { } date) return date - DateTimeOffset.UtcNow is { } wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        return null;
    }

    private static ProviderAdapterException Failure(HttpStatusCode status, string operation) => (int)status switch
    {
        403 => new ProviderAdapterException("john_deere_access_denied",
            $"John Deere refused {operation} (403). The organisation may not have granted this application access on Deere's Connections page, or a scope is missing.", false, 403),
        404 => new ProviderAdapterException("john_deere_not_found", $"John Deere returned 404 for {operation}.", false, 404),
        408 or 425 or >= 500 => new ProviderAdapterException("john_deere_unavailable", $"John Deere returned {(int)status} for {operation}.", true, (int)status),
        _ => new ProviderAdapterException("john_deere_request_failed", $"John Deere returned {(int)status} for {operation}.", false, (int)status)
    };
}

/// <summary>One job's view of the Deere API: token, request budget and the last rate-limit headers seen.</summary>
public sealed class JohnDeereSession(JohnDeereApiClient client, Guid connectionId, OAuthAccess access, int budget)
{
    public Guid ConnectionId { get; } = connectionId;
    public OAuthAccess Access { get; internal set; } = access;
    public int Budget { get; } = budget;
    public int Requests { get; private set; }
    public int? RateLimitRemaining { get; private set; }
    public DateTimeOffset? RateLimitResetAt { get; private set; }
    public bool HasBudget => Requests < Budget;
    public JohnDeereOptions Options => client.Options;

    internal bool TryUseRequest() { if (Requests >= Budget) return false; Requests++; return true; }

    internal void Observe(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
            && int.TryParse(remaining.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0)
            RateLimitRemaining = value;
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var reset)
            && long.TryParse(reset.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long epoch) && epoch > 1_000_000_000)
            RateLimitResetAt = DateTimeOffset.FromUnixTimeSeconds(epoch);
    }

    public async Task<JsonElement> GetJsonAsync(Uri uri, string operation, CancellationToken cancellationToken, string accept = JohnDeereApiClient.AxiomJson)
    {
        var (_, body, _) = await client.SendAsync(this, HttpMethod.Get, uri, accept, null, operation, cancellationToken);
        try { return JsonSerializer.Deserialize<JsonElement>(string.IsNullOrWhiteSpace(body) ? "{}" : body); }
        catch (JsonException exception)
        {
            throw new ProviderAdapterException("john_deere_response_invalid", $"John Deere returned invalid JSON for {operation}.", false, innerException: exception);
        }
    }

    /// <summary>Creates a file in the organisation and uploads its bytes; returns the Deere file id.</summary>
    public async Task<ProviderFileDelivery> UploadFileAsync(string organizationId, string fileName, byte[] content, CancellationToken cancellationToken)
    {
        Uri create = JohnDeereLinks.Combine(Options.ApiBaseUrl, $"organizations/{Uri.EscapeDataString(organizationId)}/files");
        var body = new StringContent(JsonSerializer.Serialize(new { name = fileName }), Encoding.UTF8, JohnDeereApiClient.AxiomJson);
        var (_, _, headers) = await client.SendAsync(this, HttpMethod.Post, create, JohnDeereApiClient.AxiomJson, body, "file create", cancellationToken);
        Uri location = headers.Location is { } value ? (value.IsAbsoluteUri ? value : new Uri(create, value))
            : throw new ProviderAdapterException("john_deere_file_location_missing", "John Deere created the file but returned no Location.", false);
        string fileId = location.Segments.LastOrDefault()?.Trim('/') ?? string.Empty;
        if (fileId.Length == 0) throw new ProviderAdapterException("john_deere_file_location_missing", "John Deere returned an unusable file Location.", false);
        var upload = new ByteArrayContent(content);
        upload.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        await client.SendAsync(this, HttpMethod.Put, JohnDeereLinks.Combine(Options.ApiBaseUrl, $"files/{Uri.EscapeDataString(fileId)}"),
            JohnDeereApiClient.AxiomJson, upload, "file upload", cancellationToken);
        return new ProviderFileDelivery(fileId, location.AbsoluteUri);
    }
}

/// <summary>Thrown when a job used its request budget; the adapter checkpoints and continues on the next run.</summary>
public sealed class JohnDeereBudgetExhaustedException() : Exception("The John Deere request budget for this job is used up.");

internal static class JohnDeereLinks
{
    public static Uri Combine(string baseUrl, string relative) => new($"{baseUrl.TrimEnd('/')}/{relative.TrimStart('/')}");

    public static Uri WithQuery(Uri uri, params (string Key, string? Value)[] values)
    {
        string extra = string.Join('&', values.Where(x => x.Value is not null).Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value!)}"));
        if (extra.Length == 0) return uri;
        var builder = new UriBuilder(uri);
        builder.Query = string.IsNullOrEmpty(builder.Query) || builder.Query == "?" ? extra : $"{builder.Query.TrimStart('?')}&{extra}";
        return builder.Uri;
    }

    /// <summary>The URI of the first link with this <c>rel</c> in a Deere <c>links</c> array.</summary>
    public static string? Link(JsonElement item, string rel)
    {
        if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("links", out JsonElement links) || links.ValueKind != JsonValueKind.Array) return null;
        foreach (JsonElement link in links.EnumerateArray())
            if (link.ValueKind == JsonValueKind.Object && link.String("rel") is { } name && name.Equals(rel, StringComparison.OrdinalIgnoreCase))
                return link.String("uri") ?? link.String("href");
        return null;
    }

    public static JsonElement[] Values(JsonElement page) =>
        page.ValueKind == JsonValueKind.Object && page.TryGetProperty("values", out JsonElement values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray().ToArray() : [];
}
