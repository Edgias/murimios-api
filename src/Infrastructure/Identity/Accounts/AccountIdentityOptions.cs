namespace EdgIQ.MurimiOS.Infrastructure.Identity.Accounts;

/// <summary>
/// <c>Authentication:Identity</c>. Defaults are safe for production; <see cref="Validate"/> refuses
/// weaker settings outside Development so a misconfigured host fails at startup.
/// </summary>
public sealed class AccountIdentityOptions
{
    public const string SectionName = "Authentication:Identity";

    public int PasswordRequiredLength { get; set; } = 12;
    public int PasswordRequiredUniqueChars { get; set; } = 4;
    public bool PasswordRequireDigit { get; set; }
    public bool PasswordRequireLowercase { get; set; }
    public bool PasswordRequireUppercase { get; set; }
    public bool PasswordRequireNonAlphanumeric { get; set; }
    public int LockoutMaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int AccessTokenMinutes { get; set; } = 15;
    public int SessionDays { get; set; } = 14;
    public int EmailTokenHours { get; set; } = 24;
    public bool RequireConfirmedEmail { get; set; } = true;
    public string AuthenticatorIssuer { get; set; } = "MurimiOS";
    /// <summary>Confirmed accounts with these email addresses receive the <c>platform_operator</c> claim.</summary>
    public string[] PlatformOperatorEmails { get; set; } = [];

    public void Validate(bool isDevelopment)
    {
        if (PasswordRequiredLength is < 6 or > 128 || PasswordRequiredUniqueChars is < 1 or > 32
            || LockoutMaxFailedAttempts is < 1 or > 20 || LockoutMinutes is < 1 or > 1440
            || AccessTokenMinutes is < 1 or > 60 || SessionDays is < 1 or > 90 || EmailTokenHours is < 1 or > 168
            || string.IsNullOrWhiteSpace(AuthenticatorIssuer))
            throw new InvalidOperationException("Authentication:Identity settings are out of range.");
        if (isDevelopment) return;
        if (PasswordRequiredLength < 12)
            throw new InvalidOperationException("Production Authentication:Identity:PasswordRequiredLength must be at least 12.");
        if (LockoutMaxFailedAttempts > 10)
            throw new InvalidOperationException("Production Authentication:Identity:LockoutMaxFailedAttempts must be at most 10.");
        if (!RequireConfirmedEmail)
            throw new InvalidOperationException("Production Authentication:Identity:RequireConfirmedEmail must be true.");
    }
}
