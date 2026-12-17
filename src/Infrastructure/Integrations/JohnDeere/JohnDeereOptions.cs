using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.JohnDeere;

/// <summary>
/// John Deere Operations Center settings, bound from <c>Integrations:JohnDeere</c>. The defaults point at Deere's
/// sandbox; production needs Deere to approve the application and the base URLs switched (see
/// docs/connected-provider-configuration.md). Client id and secret come from the Deere developer portal.
/// </summary>
public sealed class JohnDeereOptions
{
    public const string Section = "Integrations:JohnDeere";
    public const string ProviderCode = "john-deere";

    public OAuthClientSettings OAuth { get; set; } = new()
    {
        AuthorizationEndpoint = "https://signin.johndeere.com/oauth2/aus78tnlaysMraFhC1t7/v1/authorize",
        TokenEndpoint = "https://signin.johndeere.com/oauth2/aus78tnlaysMraFhC1t7/v1/token",
        Scopes = "ag1 eq1 files offline_access"
    };

    /// <summary>Operations Center platform API. Production: https://api.deere.com/platform.</summary>
    public string ApiBaseUrl { get; set; } = "https://sandboxapi.deere.com/platform";
    /// <summary>Equipment API (machines and implements). Deere serves it from one host.</summary>
    public string EquipmentApiBaseUrl { get; set; } = "https://equipmentapi.deere.com/isg";
    /// <summary>ISO 15143-3 (AEMP 2.0) fleet telemetry. Production: https://partneraemp.deere.com.</summary>
    public string AempBaseUrl { get; set; } = "https://sandboxaemp.deere.com";
    /// <summary>Default request budget per sync job; a feed can lower or raise it with <c>maxRequests</c> (1-500).</summary>
    public int MaxRequestsPerRun { get; set; } = 40;
    /// <summary>Longest wait honoured from a Retry-After header inside one job before the job is retried later instead.</summary>
    public int MaxInlineRetryAfterSeconds { get; set; } = 5;
}
