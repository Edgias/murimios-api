using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;

/// <summary>
/// CNH's OAuth 2.0 authorisation-code flow (Auth0 at identity.cnhind.com). The authorise request also names the
/// API <c>audience</c> and the identity <c>connection</c>; the token endpoint takes client credentials in the body.
/// The FieldOps company to sync is chosen after the callback.
/// </summary>
public sealed class CnhOAuthProfile(OAuthTokenEndpointClient tokens, IOptions<CnhOptions> options) : IOAuthProviderProfile
{
    public string ProviderCode => CnhOptions.ProviderCode;

    public Uri BuildAuthorizationUri(string state, string codeChallenge) => options.Value.OAuth.AuthorizationUri(state, codeChallenge,
    [
        new("audience", options.Value.Audience),
        new("connection", options.Value.Connection)
    ]);

    public Task<OAuthTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken) =>
        tokens.ExchangeCodeAsync(options.Value.OAuth, code, codeVerifier, cancellationToken);

    public Task<OAuthTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        tokens.RefreshAsync(options.Value.OAuth, refreshToken, cancellationToken);

    public IReadOnlyDictionary<string, string> ConfigurationFromCallback(IReadOnlyDictionary<string, string> parameters, OAuthTokenResponse issued) =>
        new Dictionary<string, string>();
}
