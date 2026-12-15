namespace EdgIQ.MurimiOS.Application.Common.Notifications;

/// <summary>
/// A way of delivering a rendered notification to one recipient, such as email. Adapters live in
/// Infrastructure and own rendering, transport and formatting; Application only names the template.
/// </summary>
public interface INotificationChannel
{
    /// <summary>The channel this adapter serves, for example <see cref="NotificationChannels.Email"/>.</summary>
    string Name { get; }

    Task SendAsync(NotificationMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// A message to send. <see cref="SensitiveKeys"/> names the values, such as action links that carry a
/// secret token, that must never be logged or recorded.
/// </summary>
public sealed record NotificationMessage(
    string Recipient,
    string TemplateKey,
    string Culture,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyCollection<string> SensitiveKeys)
{
    public const string Redacted = "[redacted]";

    /// <summary>Replaces every sensitive value, and the recipient address, that occurs in <paramref name="text"/>.</summary>
    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string result = text;
        foreach (string key in SensitiveKeys)
        {
            if (Values.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
                result = result.Replace(value, Redacted, StringComparison.Ordinal);
        }
        if (!string.IsNullOrEmpty(Recipient))
            result = result.Replace(Recipient, Redacted, StringComparison.OrdinalIgnoreCase);
        return result;
    }
}

public static class NotificationChannels
{
    public const string Email = "email";
}

public static class NotificationTemplateKeys
{
    public const string Notification = "notification";
    public const string SupplierInvitation = "supplier-invitation";
    public const string SupplierSelfServiceClaim = "supplier-self-service-claim";
    public const string SupplierSelfServiceDetach = "supplier-self-service-detach";
    public const string AccountEmailConfirmation = "account-email-confirmation";
    public const string AccountPasswordReset = "account-password-reset";
    public const string AccountInvitation = "account-invitation";
}

public static class NotificationCategories
{
    public const string SupplierInvitation = "supplier.invitation";
    public const string SupplierSelfService = "supplier.self-service";
    public const string AccountSecurity = "account.security";
}
