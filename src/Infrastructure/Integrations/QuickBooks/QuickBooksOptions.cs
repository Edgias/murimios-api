using EdgIQ.MurimiOS.Infrastructure.Integrations.OAuth;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;

/// <summary>QuickBooks Online settings, bound from the "Integrations:QuickBooks" section.</summary>
public sealed class QuickBooksOptions
{
    public const string SectionName = "Integrations:QuickBooks";
    public const string ProviderCode = "quickbooks-online";

    /// <summary>"production" or "sandbox": Intuit issues separate app keys per environment, so it is app-wide.</summary>
    public string Environment { get; set; } = "production";
    /// <summary>The Intuit app registration. Client id and secret come from secrets, never from appsettings.json.</summary>
    public OAuthClientSettings OAuth { get; set; } = new()
    {
        AuthorizationEndpoint = "https://appcenter.intuit.com/connect/oauth2",
        TokenEndpoint = "https://oauth.platform.intuit.com/oauth2/v1/tokens/bearer",
        Scopes = "com.intuit.quickbooks.accounting"
    };
    public Uri ProductionBaseUrl { get; set; } = new("https://quickbooks.api.intuit.com/");
    public Uri SandboxBaseUrl { get; set; } = new("https://sandbox-quickbooks.api.intuit.com/");
    /// <summary>Intuit retired minor versions 1-74 on 1 August 2025; 75 is the floor.</summary>
    public int MinorVersion { get; set; } = 75;
    /// <summary>Retries for HTTP 429 and 5xx before the call fails as retriable.</summary>
    public int MaximumRetries { get; set; } = 4;
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>Intuit asks clients to wait up to 60 seconds after a throttle response.</summary>
    public TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromSeconds(60);
    public int PageSize { get; set; } = 1000;
    /// <summary>Change data capture looks back at most 30 days; older checkpoints fall back to queries.</summary>
    public int ChangeDataCaptureDays { get; set; } = 29;

    public void Validate()
    {
        if (!Environment.Equals("production", StringComparison.OrdinalIgnoreCase) && !Environment.Equals("sandbox", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("QuickBooks environment must be 'production' or 'sandbox'.");
        if (!ProductionBaseUrl.IsAbsoluteUri || ProductionBaseUrl.Scheme != Uri.UriSchemeHttps
            || !SandboxBaseUrl.IsAbsoluteUri || SandboxBaseUrl.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("QuickBooks base URLs must be absolute HTTPS URLs.");
        if (MinorVersion < 75) throw new InvalidOperationException("QuickBooks minor version must be 75 or later.");
        if (MaximumRetries is < 0 or > 10 || RetryBaseDelay < TimeSpan.Zero || MaximumRetryDelay < RetryBaseDelay)
            throw new InvalidOperationException("QuickBooks retry settings are invalid.");
        if (PageSize is < 1 or > 1000) throw new InvalidOperationException("QuickBooks page size must be from 1 through 1000.");
        if (ChangeDataCaptureDays is < 1 or > 30) throw new InvalidOperationException("QuickBooks change data capture window must be 1 to 30 days.");
    }
}
