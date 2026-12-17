using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgIQ.MurimiOS.Application.Common.Abstractions;

/// <summary>
/// The secret stored (protected) in an <c>IntegrationCredential</c> for an OAuth connection. Only the refresh token is
/// persisted: access tokens can exceed the credential size limit and are cached in memory instead.
/// </summary>
public sealed record OAuthCredentialSecret(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("refreshToken")] string RefreshToken,
    [property: JsonPropertyName("scope")] string? Scope,
    [property: JsonPropertyName("obtainedAt")] DateTimeOffset ObtainedAt)
{
    public const string OAuth2Type = "oauth2";
    /// <summary>The secret provider label written on OAuth credentials.</summary>
    public const string SecretProvider = "oauth2-refresh-token";

    public static OAuthCredentialSecret Create(string refreshToken, string? scope, DateTimeOffset obtainedAt) =>
        new(OAuth2Type, refreshToken, scope, obtainedAt);

    public string Serialize() => JsonSerializer.Serialize(this);

    /// <summary>Returns null when the secret is not an OAuth refresh-token secret.</summary>
    public static OAuthCredentialSecret? TryParse(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret)) return null;
        try
        {
            OAuthCredentialSecret? value = JsonSerializer.Deserialize<OAuthCredentialSecret>(secret);
            return value is { Type: OAuth2Type } && !string.IsNullOrWhiteSpace(value.RefreshToken) ? value : null;
        }
        catch (JsonException) { return null; }
    }
}
