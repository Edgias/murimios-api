namespace EdgIQ.MurimiOS.Application.Common.Payments;

/// <summary>Bound from <c>Payments</c>. An empty <see cref="Provider"/> turns payments off.</summary>
public sealed class PaymentOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// The platform default provider key: <c>stripe</c>, <c>fake</c> (Development and tests only), or empty
    /// for none. Used for a tenant whose country and currency match no row in <c>saas.payment_routes</c>
    /// (task 28) and no platform default row.
    /// </summary>
    public string Provider { get; set; } = string.Empty;

    /// <summary>
    /// Further provider keys to register besides <see cref="Provider"/>, for example
    /// <c>fake-mobile-money</c> in Development. Routing rows can only name registered providers.
    /// </summary>
    public string[]? Providers { get; set; }

    /// <summary>App paths (under <c>Notifications:Links:BaseUrl</c>) the hosted pages return to.</summary>
    public string CheckoutSuccessPath { get; set; } = "/billing/checkout/complete";
    public string CheckoutCancelPath { get; set; } = "/billing";
    public string PortalReturnPath { get; set; } = "/billing";
    /// <summary>Linked from dunning emails.</summary>
    public string BillingPagePath { get; set; } = "/billing";

    public DunningOptions Dunning { get; set; } = new();
    public BillingReconciliationOptions Reconciliation { get; set; } = new();

    public bool Enabled => !string.IsNullOrWhiteSpace(Provider);
    public string ProviderName => Provider.Trim().ToLowerInvariant();

    /// <summary>Every provider key to register: the default first, then <see cref="Providers"/>, without duplicates.</summary>
    public IReadOnlyList<string> RegisteredProviderNames => new[] { Provider }.Concat(Providers ?? [])
        .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();

    public void Validate()
    {
        foreach (string path in new[] { CheckoutSuccessPath, CheckoutCancelPath, PortalReturnPath, BillingPagePath })
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal))
                throw new InvalidOperationException("Payment return paths must be application-relative.");
        Dunning.Validate();
        Reconciliation.Validate();
    }
}

/// <summary>
/// After a failed payment: reminders at <see cref="ReminderDays"/> after the first failure, then suspension
/// when <see cref="GraceDays"/> have passed without payment.
/// </summary>
public sealed class DunningOptions
{
    private static readonly int[] DefaultReminderDays = [0, 3, 7];

    /// <summary>Days after the first failed payment. Defaults to 0, 3 and 7.</summary>
    public int[]? ReminderDays { get; set; }
    public int GraceDays { get; set; } = 14;
    public int PollMinutes { get; set; } = 15;

    public IReadOnlyList<TimeSpan> ReminderOffsets => (ReminderDays is { Length: > 0 } days ? days : DefaultReminderDays)
        .Select(day => TimeSpan.FromDays(day)).ToArray();
    public TimeSpan GracePeriod => TimeSpan.FromDays(GraceDays);

    public void Validate()
    {
        int[] days = ReminderDays is { Length: > 0 } configured ? configured : DefaultReminderDays;
        if (GraceDays is < 1 or > 90 || PollMinutes is < 1 or > 1_440
            || days.Any(day => day < 0 || day >= GraceDays) || days.Distinct().Count() != days.Length || !days.SequenceEqual(days.Order()))
            throw new InvalidOperationException("Payments:Dunning needs ascending, distinct reminder days inside a grace period of 1 to 90 days.");
    }
}

public sealed class BillingReconciliationOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>UTC hour after which the daily run starts.</summary>
    public int HourUtc { get; set; } = 2;

    public void Validate()
    {
        if (HourUtc is < 0 or > 23) throw new InvalidOperationException("Payments:Reconciliation:HourUtc must be 0 to 23.");
    }
}
