using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

/// <summary>
/// RFC 6749 token endpoint calls shared by every OAuth provider profile: authorisation-code exchange and refresh,
/// with HTTP Basic client authentication. <c>invalid_grant</c> becomes <see cref="OAuthGrantRevokedException"/>;
/// throttling and server errors become retriable <see cref="ProviderAdapterException"/>s. Tokens are never logged
/// or placed in exception messages.
/// </summary>
public sealed class OAuthTokenEndpointClient(HttpClient httpClient, TimeProvider clock)
{
    public Task<OAuthTokenResponse> ExchangeCodeAsync(OAuthClientSettings client, string code, string? codeVerifier,
        CancellationToken cancellationToken)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", client.RedirectUri)
        };
        if (!string.IsNullOrEmpty(codeVerifier)) form.Add(new("code_verifier", codeVerifier));
        return SendAsync(client, form, null, cancellationToken);
    }

    public Task<OAuthTokenResponse> RefreshAsync(OAuthClientSettings client, string refreshToken, CancellationToken cancellationToken)
    {
        var form = new List<KeyValuePair<string, string>> { new("grant_type", "refresh_token"), new("refresh_token", refreshToken) };
        // Providers that take client credentials in the body (Auth0, for CNH) also expect the registered redirect URI here.
        if (client.ClientAuthentication == OAuthClientAuthentication.RequestBody) form.Add(new("redirect_uri", client.RedirectUri));
        return SendAsync(client, form, refreshToken, cancellationToken);
    }

    private async Task<OAuthTokenResponse> SendAsync(OAuthClientSettings client, IEnumerable<KeyValuePair<string, string>> form,
        string? previousRefreshToken, CancellationToken cancellationToken)
    {
        client.EnsureConfigured();
        bool inBody = client.ClientAuthentication == OAuthClientAuthentication.RequestBody;
        if (inBody) form = form.Concat([new("client_id", client.ClientId), new("client_secret", client.ClientSecret)]);
        using var request = new HttpRequestMessage(HttpMethod.Post, client.TokenEndpoint) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!inBody)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(client.ClientId)}:{Uri.EscapeDataString(client.ClientSecret)}")));
        DateTimeOffset now = clock.GetUtcNow();
        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken);
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        JsonElement root = TryParse(body);
        if (!response.IsSuccessStatusCode)
        {
            string? error = root.ValueKind == JsonValueKind.Object ? root.String("error") : null;
            if (error is "invalid_grant" || (response.StatusCode == HttpStatusCode.BadRequest && error is "invalid_request" && previousRefreshToken is not null))
                throw new OAuthGrantRevokedException($"The provider refused the OAuth grant ({error}).");
            bool retry = (int)response.StatusCode is 408 or 425 or 429 or >= 500;
            throw new ProviderAdapterException(retry ? "oauth_token_endpoint_unavailable" : "oauth_token_request_failed",
                $"The provider's token endpoint returned {(int)response.StatusCode}{(error is null ? string.Empty : $" ({error})")}.",
                retry, (int)response.StatusCode);
        }
        string accessToken = root.ValueKind == JsonValueKind.Object ? root.String("access_token") ?? string.Empty : string.Empty;
        if (accessToken.Length == 0)
            throw new ProviderAdapterException("oauth_token_response_invalid", "The token endpoint returned no access token.", false);
        int expiresIn = Seconds(root, "expires_in") ?? 3_600;
        string? refreshToken = root.String("refresh_token");
        int? refreshExpiresIn = Seconds(root, "refresh_token_expires_in") ?? Seconds(root, "x_refresh_token_expires_in");
        return new OAuthTokenResponse(accessToken, now.AddSeconds(Math.Max(60, expiresIn)),
            string.IsNullOrWhiteSpace(refreshToken) ? null : refreshToken,
            refreshExpiresIn is { } seconds && seconds > 0 ? now.AddSeconds(seconds) : null, root.String("scope"));
    }

    private static JsonElement TryParse(string body)
    {
        try { return string.IsNullOrWhiteSpace(body) ? default : JsonSerializer.Deserialize<JsonElement>(body); }
        catch (JsonException) { return default; }
    }

    private static int? Seconds(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(name, out JsonElement value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)) return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed : null;
    }
}

/// <summary>An OAuth client registration: endpoints, client credentials and the registered redirect URI.</summary>
public sealed class OAuthClientSettings
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string AuthorizationEndpoint { get; set; } = string.Empty;
    public string TokenEndpoint { get; set; } = string.Empty;
    /// <summary>The page that receives the provider redirect (normally the PWA), registered with the provider.</summary>
    public string RedirectUri { get; set; } = string.Empty;
    public string Scopes { get; set; } = string.Empty;
    /// <summary>How the token endpoint receives the client credentials: HTTP Basic (default) or form fields in the body.</summary>
    public OAuthClientAuthentication ClientAuthentication { get; set; } = OAuthClientAuthentication.Basic;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && Https(AuthorizationEndpoint) && Https(TokenEndpoint) && Uri.TryCreate(RedirectUri, UriKind.Absolute, out _);

    public void EnsureConfigured()
    {
        if (!IsConfigured)
            throw new InvalidOperationException("The OAuth client is not configured: set the client id, client secret, HTTPS endpoints and redirect URI.");
    }

    /// <summary>Builds the authorisation URL with the standard parameters plus any provider extras.</summary>
    public Uri AuthorizationUri(string state, string? codeChallenge, IEnumerable<KeyValuePair<string, string>>? extra = null)
    {
        EnsureConfigured();
        var query = new List<KeyValuePair<string, string>>
        {
            new("response_type", "code"),
            new("client_id", ClientId),
            new("redirect_uri", RedirectUri),
            new("scope", Scopes.Trim()),
            new("state", state)
        };
        if (!string.IsNullOrEmpty(codeChallenge)) { query.Add(new("code_challenge", codeChallenge)); query.Add(new("code_challenge_method", "S256")); }
        if (extra is not null) query.AddRange(extra);
        var builder = new UriBuilder(AuthorizationEndpoint)
        {
            Query = string.Join('&', query.Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}"))
        };
        return builder.Uri;
    }

    private static bool Https(string value) => Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps;
}

/// <summary>RFC 6749 section 2.3.1 client authentication at the token endpoint.</summary>
public enum OAuthClientAuthentication
{
    /// <summary><c>client_secret_basic</c>: an HTTP Basic Authorization header.</summary>
    Basic = 0,
    /// <summary><c>client_secret_post</c>: <c>client_id</c> and <c>client_secret</c> form fields.</summary>
    RequestBody = 1
}
