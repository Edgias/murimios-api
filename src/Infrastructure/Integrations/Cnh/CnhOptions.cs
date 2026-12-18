using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.Cnh;

/// <summary>
/// CNH FieldOps settings (Case IH, New Holland, STEYR), bound from <c>Integrations:Cnh</c>. The defaults point at
/// CNH's staging environment; production needs CNH to promote the application, which issues new credentials and a
/// new subscription key (see docs/connected-provider-configuration.md). Client id, client secret and the
/// API subscription key come from the CNH Developer Portal (develop.cnh.com).
/// </summary>
public sealed class CnhOptions
{
    public const string Section = "Integrations:Cnh";
    public const string ProviderCode = "cnh-fieldops";

    /// <summary>CNH identity (Auth0). Production: https://identity.cnhind.com/authorize and /oauth/token. Credentials go in the request body.</summary>
    public OAuthClientSettings OAuth { get; set; } = new()
    {
        AuthorizationEndpoint = "https://stg.identity.cnhind.com/authorize",
        TokenEndpoint = "https://stg.identity.cnhind.com/oauth/token",
        Scopes = "offline_access",
        ClientAuthentication = OAuthClientAuthentication.RequestBody
    };

    /// <summary>The <c>audience</c> authorisation parameter. Production: https://api-data.cnh.com/.</summary>
    public string Audience { get; set; } = "https://sandbox.api-data.cnh.com/";
    /// <summary>The <c>connection</c> authorisation parameter. Production agriculture: PROD-ADFS-CONN.</summary>
    public string Connection { get; set; } = "STG-ADFS-CONN";
    /// <summary>FieldOps API host. Production: https://api-data.cnh.com/v1.</summary>
    public string ApiBaseUrl { get; set; } = "https://stg.api-data.cnh.com/v1";
    /// <summary>The application's environment-specific API subscription key, sent as <c>Ocp-Apim-Subscription-Key</c>. A secret.</summary>
    public string SubscriptionKey { get; set; } = string.Empty;
    /// <summary>Default request budget per sync job; a feed can lower or raise it with <c>maxRequests</c> (1-1000).</summary>
    public int MaxRequestsPerRun { get; set; } = 200;
    /// <summary>Longest wait honoured from a Retry-After header inside one job before the job is retried later instead.</summary>
    public int MaxInlineRetryAfterSeconds { get; set; } = 5;
    /// <summary>Largest operation file downloaded to read ISOXML totals; larger files are staged without totals.</summary>
    public int MaxOperationFileBytes { get; set; } = 52_428_800;
}
