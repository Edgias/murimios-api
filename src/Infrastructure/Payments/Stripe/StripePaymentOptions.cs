namespace EdgIQ.MurimiOS.Infrastructure.Payments.Stripe;
using BillingInterval = global::EdgIQ.MurimiOS.Domain.TenantSubscription.BillingInterval;

/// <summary>
/// Bound from <c>Payments:Stripe</c>. Keys come from configuration or the secret store (environment
/// variables in the deployment) and are never logged or returned.
/// </summary>
public sealed class StripePaymentOptions
{
    public const string SectionName = "Payments:Stripe";

    public string SecretKey { get; set; } = string.Empty;
    public string WebhookSigningSecret { get; set; } = string.Empty;
    public int WebhookToleranceSeconds { get; set; } = 300;

    /// <summary>
    /// When no <see cref="PriceMappings"/> entry matches a plan version, look the price up by its Stripe lookup
    /// key <c>murimios:{planCode}:v{planVersion}:{currency}:{interval}</c> (lower case).
    /// </summary>
    public bool UseLookupKeys { get; set; } = true;

    /// <summary>Plan version to Stripe price ids. The most specific match (with plan version) wins.</summary>
    public List<StripePriceMapping> PriceMappings { get; set; } = [];

    /// <summary>Overrides the API base URL; only for tests.</summary>
    public string? ApiBase { get; set; }

    public override string ToString() => "StripePaymentOptions(secrets redacted)";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(SecretKey) || !SecretKey.StartsWith("sk_", StringComparison.Ordinal) && !SecretKey.StartsWith("rk_", StringComparison.Ordinal))
            throw new InvalidOperationException("Payments:Stripe:SecretKey must be a Stripe secret or restricted key.");
        if (string.IsNullOrWhiteSpace(WebhookSigningSecret) || !WebhookSigningSecret.StartsWith("whsec_", StringComparison.Ordinal))
            throw new InvalidOperationException("Payments:Stripe:WebhookSigningSecret must be a Stripe webhook signing secret.");
        if (WebhookToleranceSeconds is < 30 or > 3_600)
            throw new InvalidOperationException("Payments:Stripe:WebhookToleranceSeconds must be between 30 and 3600.");
        foreach (StripePriceMapping mapping in PriceMappings) mapping.Validate();
    }
}

public sealed class StripePriceMapping
{
    public string PlanCode { get; set; } = string.Empty;
    /// <summary>Null matches every version of the plan code.</summary>
    public int? PlanVersion { get; set; }
    public string Currency { get; set; } = string.Empty;
    /// <summary>Null matches either interval.</summary>
    public BillingInterval? Interval { get; set; }
    public string PriceId { get; set; } = string.Empty;

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(PlanCode) || Currency.Trim().Length != 3 || !PriceId.StartsWith("price_", StringComparison.Ordinal))
            throw new InvalidOperationException("Each Payments:Stripe:PriceMappings entry needs PlanCode, a 3-letter Currency and a price_ PriceId.");
    }
}
