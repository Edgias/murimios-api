namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>
/// Provider-specific half of the shared OAuth 2.0 authorisation-code flow. One implementation per provider code
/// (for example <c>john-deere</c> or <c>quickbooks</c>) lives in Infrastructure; Application only sees this port.
/// </summary>
public interface IOAuthProviderProfile
{
    /// <summary>The connection provider code this profile serves, lower case.</summary>
    string ProviderCode { get; }

    /// <summary>The authorisation URL the user is sent to. Profiles that do not support PKCE ignore the challenge.</summary>
    Uri BuildAuthorizationUri(string state, string codeChallenge);

    /// <summary>Exchanges an authorisation code. Throws <see cref="OAuthGrantRevokedException"/> when the code is refused.</summary>
    Task<OAuthTokenResponse> ExchangeCodeAsync(string code, string codeVerifier, CancellationToken cancellationToken);

    /// <summary>Uses a refresh token. Throws <see cref="OAuthGrantRevokedException"/> when the grant is revoked or expired.</summary>
    Task<OAuthTokenResponse> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// Connection configuration values to merge after a successful exchange, taken from the provider's callback
    /// parameters (for example QuickBooks <c>realmId</c>). Return an empty dictionary when nothing applies.
    /// Values must already be validated; they are written into the connection's configuration JSON.
    /// </summary>
    IReadOnlyDictionary<string, string> ConfigurationFromCallback(IReadOnlyDictionary<string, string> parameters,
        OAuthTokenResponse tokens);
}

/// <summary>A token endpoint answer. <see cref="RefreshToken"/> is null when the provider did not rotate it.</summary>
public sealed record OAuthTokenResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, string? RefreshToken,
    DateTimeOffset? RefreshTokenExpiresAt, string? Scope);

/// <summary>The provider answered <c>invalid_grant</c>: the stored grant is unusable and the user must reconnect.</summary>
public sealed class OAuthGrantRevokedException(string message, Exception? innerException = null) : Exception(message, innerException);
