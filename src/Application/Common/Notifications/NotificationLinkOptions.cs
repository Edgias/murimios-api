namespace EdgIQ.MurimiOS.Application.Common.Notifications;

/// <summary>
/// Where links in outgoing messages point. Paths may contain <c>{token}</c>; the token goes in the
/// URL fragment by default so it is not sent to servers or written to access logs.
/// </summary>
public sealed class NotificationLinkOptions
{
    public const string SectionName = "Notifications:Links";

    public string BaseUrl { get; set; } = string.Empty;
    public string SupplierInvitationPath { get; set; } = "/supplier-portal/invitations/accept#token={token}";
    public string SupplierSelfServicePath { get; set; } = "/supplier-portal/actions#token={token}";
    public string AccountEmailConfirmationPath { get; set; } = "/account/confirm-email#token={token}";
    public string AccountPasswordResetPath { get; set; } = "/account/reset-password#token={token}";
    public string AccountInvitationPath { get; set; } = "/account/accept-invitation#token={token}";
    /// <summary>Where an invitation for an account that already has a password points; no token.</summary>
    public string AccountSignInPath { get; set; } = "/account/sign-in";

    public bool IsConfigured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    public string Build(string pathTemplate, string? token = null)
    {
        if (!IsConfigured) throw new InvalidOperationException("Notifications:Links:BaseUrl must be an absolute http or https URL.");
        string path = token is null ? pathTemplate : pathTemplate.Replace("{token}", Uri.EscapeDataString(token), StringComparison.Ordinal);
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal))
            throw new InvalidOperationException("Notification link paths must be application-relative.");
        return BaseUrl.TrimEnd('/') + path;
    }

    public void Validate()
    {
        if (!string.IsNullOrWhiteSpace(BaseUrl) && !IsConfigured)
            throw new InvalidOperationException("Notifications:Links:BaseUrl must be an absolute http or https URL.");
        foreach (string path in new[] { SupplierInvitationPath, SupplierSelfServicePath,
            AccountEmailConfirmationPath, AccountPasswordResetPath, AccountInvitationPath })
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || !path.Contains("{token}", StringComparison.Ordinal))
                throw new InvalidOperationException("Notification link paths must be application-relative and contain {token}.");
        }
    }
}
