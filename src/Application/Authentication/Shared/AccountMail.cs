using System.Globalization;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Authentication.Shared;

/// <summary>Queues account emails through the task 14 notification channel. The link is a sensitive value.</summary>
public static class AccountMail
{
    public static UseCaseResult LinksNotConfigured() => UseCaseResults.Conflict(new
    {
        code = "notification_links_not_configured",
        message = "Account emails need Notifications:Links:BaseUrl to be configured."
    });

    /// <summary>Adds the delivery to the change tracker under <paramref name="tenantId"/>; the caller saves.</summary>
    public static void Enqueue(IPlatformDbContext db, INotificationPayloadProtector protector, NotificationLinkOptions links,
        Guid tenantId, string templateKey, string pathTemplate, AccountLink link, IReadOnlyDictionary<string, string>? extraValues = null,
        Guid? membershipId = null)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["displayName"] = link.User.DisplayName,
            ["actionUrl"] = links.Build(pathTemplate, link.LinkToken),
            ["expiresAt"] = link.ExpiresAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)
        };
        foreach (KeyValuePair<string, string> extra in extraValues ?? new Dictionary<string, string>()) values[extra.Key] = extra.Value;
        NotificationDeliveryRequests.Enqueue(db, protector, tenantId, new NotificationDeliveryRequest(
            NotificationChannels.Email, NotificationCategories.AccountSecurity, templateKey, link.User.Email, values, ["actionUrl"],
            RecipientMembershipId: membershipId, SubjectType: "Account"), DateTimeOffset.UtcNow);
    }

    /// <summary>Queues an account email under <see cref="AccountTenant"/> in the control database and saves.</summary>
    public static async Task SendAccountEmailAsync(IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
        INotificationPayloadProtector protector, NotificationLinkOptions links, string templateKey, string pathTemplate, AccountLink link,
        CancellationToken cancellationToken)
    {
        if (!tenant.IsResolved) tenant.Resolve(AccountTenant.Id);
        using IDisposable control = routing.EnterControlPlane();
        Enqueue(db, protector, links, AccountTenant.Id, templateKey, pathTemplate, link);
        await db.SaveChangesAsync(cancellationToken);
    }

    public static UseCaseResult Error(int status, string code, string message, IReadOnlyList<string>? errors = null) =>
        UseCaseResults.Json(errors is { Count: > 0 } ? new { code, message, errors } : (object)new { code, message }, statusCode: status);
}
