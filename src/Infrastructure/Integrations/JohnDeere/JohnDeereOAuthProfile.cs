using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;

/// <summary>Deere's OAuth 2.0 authorisation-code flow (Okta, PKCE supported). Organisation choice happens after the callback.</summary>
public sealed class JohnDeereOAuthProfile(OAuthTokenEndpointClient tokens, IOptions<JohnDeereOptions> options) : IOAuthProviderProfile
{
    public string ProviderCode => JohnDeereOptions.ProviderCode;

    public Uri BuildAuthorizationUri(string state, string codeChallenge) => options.Value.OAuth.AuthorizationUri(state, codeChallenge);

    public Task<OAuthTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken) =>
        tokens.ExchangeCodeAsync(options.Value.OAuth, code, codeVerifier, cancellationToken);

    public Task<OAuthTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        tokens.RefreshAsync(options.Value.OAuth, refreshToken, cancellationToken);

    public IReadOnlyDictionary<string, string> ConfigurationFromCallback(IReadOnlyDictionary<string, string> parameters, OAuthTokenResponse issued) =>
        new Dictionary<string, string>();
}
