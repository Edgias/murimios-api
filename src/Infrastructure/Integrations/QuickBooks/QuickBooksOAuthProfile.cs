using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;

/// <summary>
/// Intuit OAuth 2.0 (authorisation code) for QuickBooks Online. Access tokens last one hour; the refresh token
/// rotates about every 24 hours and reusing a rotated one revokes the grant, which the shared token source
/// handles by persisting every rotation under a per-connection lock. Intuit appends <c>realmId</c> (the
/// company id) to the redirect; it is written to the connection configuration with the app environment.
/// </summary>
public sealed class QuickBooksOAuthProfile(OAuthTokenEndpointClient tokens, IOptions<QuickBooksOptions> options) : IOAuthProviderProfile
{
    public string ProviderCode => QuickBooksOptions.ProviderCode;

    // Intuit's authorisation server does not use PKCE for confidential (server-side) clients; the challenge is ignored.
    public Uri BuildAuthorizationUri(string state, string codeChallenge) => options.Value.OAuth.AuthorizationUri(state, null);

    public Task<OAuthTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken) =>
        tokens.ExchangeCodeAsync(options.Value.OAuth, code, null, cancellationToken);

    public Task<OAuthTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        tokens.RefreshAsync(options.Value.OAuth, refreshToken, cancellationToken);

    public IReadOnlyDictionary<string, string> ConfigurationFromCallback(IReadOnlyDictionary<string, string> parameters, OAuthTokenResponse tokenResponse)
    {
        string realm = (parameters.TryGetValue("realmId", out string? value) ? value : null)?.Trim() ?? string.Empty;
        if (realm.Length is 0 or > 40 || !realm.All(char.IsAsciiDigit))
            throw new ArgumentException("QuickBooks returned no valid realmId with the authorisation code.");
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["realmId"] = realm,
            ["environment"] = options.Value.Environment.ToLowerInvariant()
        };
    }
}
