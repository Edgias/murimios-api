using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;

/// <summary>
/// HTTP access to the CNH FieldOps API for one connection. Adds the bearer token from the shared OAuth token source
/// and the application's subscription key, refreshes once on 401, honours a short Retry-After on 429 (CNH allows
/// 120 calls per second) and otherwise fails the job as retriable, enforces a per-job request budget, and only calls
/// CNH API hosts so neither the token nor the key leaves CNH. Logs carry the connection, operation and status only.
/// </summary>
public sealed class CnhApiClient(HttpClient httpClient, IProviderAccessTokenSource tokens, IOptions<CnhOptions> options,
    ILogger<CnhApiClient> logger)
{
    public const string SubscriptionKeyHeader = "Ocp-Apim-Subscription-Key";

    public async Task<CnhSession> OpenAsync(Guid connectionId, int budget, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Options.SubscriptionKey))
            throw new ProviderAdapterException("cnh_subscription_key_missing",
                "Set Integrations:Cnh:SubscriptionKey to the FieldOps API subscription key from the CNH Developer Portal.", false);
        OAuthAccess access = await tokens.GetAccessAsync(connectionId, cancellationToken);
        return new CnhSession(this, connectionId, access, Math.Clamp(budget, 1, 1_000));
    }

    internal CnhOptions Options => options.Value;

    internal async Task<CnhResponse> SendAsync(CnhSession session, HttpMethod method, Uri uri, string accept, Func<HttpContent>? content,
        string operation, CancellationToken cancellationToken)
    {
        if (!IsCnhHost(uri)) throw new ProviderAdapterException("cnh_link_untrusted", $"Refusing to call {uri.Host} with CNH credentials.", false);
        bool refreshed = false, waited = false;
        while (true)
        {
            if (!session.TryUseRequest()) throw new CnhBudgetExhaustedException();
            using var request = new HttpRequestMessage(method, uri) { Content = content?.Invoke() };
            request.Headers.Accept.ParseAdd(accept);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Access.AccessToken);
            request.Headers.TryAddWithoutValidation(SubscriptionKeyHeader, Options.SubscriptionKey);
            using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
            logger.LogDebug("CNH FieldOps {Operation} for connection {ConnectionId} returned {StatusCode}.", operation, session.ConnectionId, (int)response.StatusCode);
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
                logger.LogWarning("CNH FieldOps throttled {Operation} for connection {ConnectionId}; retry after {RetryAfter}.",
                    operation, session.ConnectionId, retryAfter);
                throw new ProviderAdapterException("cnh_rate_limited",
                    $"CNH FieldOps rate limit reached during {operation}; the job will retry{(retryAfter is { } wait ? $" after {wait.TotalSeconds:0} s or later" : " later")}.",
                    true, 429);
            }
            if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, operation);
            long? length = response.Content.Headers.ContentLength;
            if (length > Options.MaxOperationFileBytes)
                throw new CnhResponseTooLargeException(length.Value);
            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (body.LongLength > Options.MaxOperationFileBytes) throw new CnhResponseTooLargeException(body.LongLength);
            return new CnhResponse(response.StatusCode, body, response.Content.Headers.ContentType?.MediaType);
        }
    }

    /// <summary>The configured API host or a CNH FieldOps API host, over HTTPS.</summary>
    internal bool IsCnhHost(Uri uri) => uri.Scheme == Uri.UriSchemeHttps
        && (uri.Host.Equals("api-data.cnh.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".api-data.cnh.com", StringComparison.OrdinalIgnoreCase)
            || Uri.TryCreate(Options.ApiBaseUrl, UriKind.Absolute, out Uri? configured) && configured.Host.Equals(uri.Host, StringComparison.OrdinalIgnoreCase));

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta) return delta;
        if (response.Headers.RetryAfter?.Date is { } date) return date - DateTimeOffset.UtcNow is { } wait && wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        return null;
    }

    private static ProviderAdapterException Failure(HttpStatusCode status, string operation) => (int)status switch
    {
        403 => new ProviderAdapterException("cnh_access_denied",
            $"CNH FieldOps refused {operation} (403). The signed-in user may lack the Farm Manager title on the company, or the vehicle's telemetry EULA has not been accepted.", false, 403),
        404 => new ProviderAdapterException("cnh_not_found", $"CNH FieldOps returned 404 for {operation}.", false, 404),
        408 or 425 or >= 500 => new ProviderAdapterException("cnh_unavailable", $"CNH FieldOps returned {(int)status} for {operation}.", true, (int)status),
        _ => new ProviderAdapterException("cnh_request_failed", $"CNH FieldOps returned {(int)status} for {operation}.", false, (int)status)
    };
}

internal sealed record CnhResponse(HttpStatusCode Status, byte[] Body, string? MediaType)
{
    public string Text => Encoding.UTF8.GetString(Body);
}

/// <summary>One job's view of the FieldOps API: token, request budget and base URL.</summary>
public sealed class CnhSession(CnhApiClient client, Guid connectionId, OAuthAccess access, int budget)
{
    public Guid ConnectionId { get; } = connectionId;
    public OAuthAccess Access { get; internal set; } = access;
    public int Budget { get; } = budget;
    public int Requests { get; private set; }
    public CnhOptions Options => client.Options;

    internal bool TryUseRequest() { if (Requests >= Budget) return false; Requests++; return true; }

    /// <summary>An absolute URI under the configured API base, or a root-relative link (for example a file's <c>downloadUrl</c>) resolved against it.</summary>
    public Uri Url(string relative)
    {
        if (Uri.TryCreate(relative, UriKind.Absolute, out Uri? absolute) && absolute.Scheme is "https" or "http") return absolute;
        return new($"{Options.ApiBaseUrl.TrimEnd('/')}/{relative.TrimStart('/')}");
    }

    public static Uri WithQuery(Uri uri, params (string Key, string? Value)[] values)
    {
        string extra = string.Join('&', values.Where(x => x.Value is not null).Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value!)}"));
        if (extra.Length == 0) return uri;
        var builder = new UriBuilder(uri);
        builder.Query = string.IsNullOrEmpty(builder.Query) || builder.Query == "?" ? extra : $"{builder.Query.TrimStart('?')}&{extra}";
        return builder.Uri;
    }

    public async Task<JsonElement> GetJsonAsync(Uri uri, string operation, CancellationToken cancellationToken)
    {
        CnhResponse response = await client.SendAsync(this, HttpMethod.Get, uri, "application/json", null, operation, cancellationToken);
        try { return JsonSerializer.Deserialize<JsonElement>(response.Body.Length == 0 ? "{}"u8 : response.Body); }
        catch (JsonException exception)
        {
            throw new ProviderAdapterException("cnh_response_invalid", $"CNH FieldOps returned invalid JSON for {operation}.", false, innerException: exception);
        }
    }

    /// <summary>A text body; the ISO 15143-3 fleet endpoints answer in XML.</summary>
    public async Task<string> GetTextAsync(Uri uri, string accept, string operation, CancellationToken cancellationToken) =>
        (await client.SendAsync(this, HttpMethod.Get, uri, accept, null, operation, cancellationToken)).Text;

    public async Task<byte[]> GetBytesAsync(Uri uri, string operation, CancellationToken cancellationToken) =>
        (await client.SendAsync(this, HttpMethod.Get, uri, "application/octet-stream, application/zip, */*", null, operation, cancellationToken)).Body;

    /// <summary>Uploads one data file to the company (<c>POST companies/{id}/files</c>, multipart) and returns CNH's file id.</summary>
    public async Task<ProviderFileDelivery> UploadFileAsync(string companyId, string fileName, string fileType, byte[] content,
        CancellationToken cancellationToken)
    {
        Uri uri = Url($"companies/{Uri.EscapeDataString(companyId)}/files");
        HttpContent Body()
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
            form.Add(file, "file", fileName);
            form.Add(new StringContent(fileType), "fileType");
            return form;
        }
        CnhResponse response = await client.SendAsync(this, HttpMethod.Post, uri, "application/json", Body, "file upload", cancellationToken);
        string? fileId = null;
        try
        {
            JsonElement root = JsonSerializer.Deserialize<JsonElement>(response.Body.Length == 0 ? "{}"u8 : response.Body);
            fileId = CnhMapping.Text(root, "fileId") ?? CnhMapping.Text(root, "id");
        }
        catch (JsonException) { }
        if (fileId is null) throw new ProviderAdapterException("cnh_file_id_missing", "CNH FieldOps accepted the upload but returned no file id.", false);
        return new ProviderFileDelivery(fileId, Url($"companies/{Uri.EscapeDataString(companyId)}/files/{Uri.EscapeDataString(fileId)}").AbsoluteUri);
    }

    internal static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

/// <summary>Thrown when a job used its request budget; the adapter checkpoints and continues on the next run.</summary>
public sealed class CnhBudgetExhaustedException() : Exception("The CNH FieldOps request budget for this job is used up.");

/// <summary>Thrown when a response is larger than <see cref="CnhOptions.MaxOperationFileBytes"/>.</summary>
public sealed class CnhResponseTooLargeException(long bytes) : Exception($"The CNH FieldOps response of {bytes} bytes is over the configured limit.");
