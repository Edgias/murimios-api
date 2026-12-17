namespace EdgIQ.MurimiOS.Domain.PaymentRoute;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

/// <summary>
/// Platform-wide routing of tenants to a payment provider by country and billing currency (task 28). A null
/// <see cref="CountryCode"/> or <see cref="Currency"/> matches any; the row with both null is the platform
/// default. A null <see cref="Provider"/> means "no payment provider": tenants matched by the row are invoiced
/// and marked paid by a platform operator. Rows are never edited or deleted: a change retires the current
/// row and adds a new one, so the table is its own history.
/// </summary>
/// <remarks>
/// This is platform configuration, not tenant data, so unlike tenant entities it has no tenant id and no
/// row-level security. Only platform operators change it, through the SaaS control plane.
/// </remarks>
public sealed class PaymentRoute
{
    private PaymentRoute() { }

    public PaymentRoute(Guid id, string? countryCode, string? currency, string? provider, string reason, DateTimeOffset createdAt, string createdBy)
    {
        if (id == Guid.Empty) throw new ArgumentException("A payment route id is required.", nameof(id));
        Id = id;
        CountryCode = string.IsNullOrWhiteSpace(countryCode) ? null : TenantAccount.Country(countryCode);
        Currency = string.IsNullOrWhiteSpace(currency) ? null : TenantAccount.Currency(currency);
        Provider = string.IsNullOrWhiteSpace(provider) ? null : TenantAccount.Code(provider, 40);
        Reason = TenantAccount.Text(reason, 1_000);
        CreatedAt = createdAt.ToUniversalTime();
        CreatedBy = TenantAccount.Text(createdBy, 240);
    }

    public Guid Id { get; private set; }
    public string? CountryCode { get; private set; }
    public string? Currency { get; private set; }
    public string? Provider { get; private set; }
    public string Reason { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset? RetiredAt { get; private set; }
    public string? RetiredBy { get; private set; }
    public string? RetiredReason { get; private set; }

    public bool IsActive => RetiredAt is null;

    /// <summary>How specific the row is: country and currency 3, country only 2, currency only 1, default 0.</summary>
    public int Specificity => (CountryCode is null ? 0 : 2) + (Currency is null ? 0 : 1);

    public bool Matches(string countryCode, string currency)
        => (CountryCode is null || string.Equals(CountryCode, countryCode, StringComparison.OrdinalIgnoreCase))
           && (Currency is null || string.Equals(Currency, currency, StringComparison.OrdinalIgnoreCase));

    public void Retire(DateTimeOffset at, string by, string reason)
    {
        if (!IsActive) throw new InvalidOperationException("The payment route is already retired.");
        RetiredAt = at.ToUniversalTime();
        RetiredBy = TenantAccount.Text(by, 240);
        RetiredReason = TenantAccount.Text(reason, 1_000);
    }
}
