using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Application.Common.Authentication;
using SecurityEvent = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEvent;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

/// <summary>
/// Accounts are global, but security events, notification deliveries and outbox messages are tenant-owned
/// rows. Account-level records (sign-in, lockout, email confirmation) are therefore written under this
/// reserved tenant id in the control database. No membership can exist in it and the API refuses it as
/// a tenant selection.
/// </summary>
public static class AccountTenant
{
    public static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-00000000a001");

    public static bool IsReserved(Guid tenantId) => tenantId == Id;
}

/// <summary>Claim names in MurimiOS-issued access tokens.</summary>
public static class AccountClaimTypes
{
    public const string Subject = "sub";
    public const string SessionId = "sid";
    public const string AuthenticationMethods = "amr";
    public const string AuthenticationTime = "auth_time";
    public const string SessionExpiry = "exp";
    public const string AuthenticationMethod = "auth_method";
    public const string Email = "email";
    public const string PlatformOperator = "platform_operator";
    public const string PasswordMethod = "password";
}

/// <summary>Writes account-level security events under <see cref="AccountTenant"/>.</summary>
public static class AccountSecurityLog
{
    public static async Task RecordAsync(IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
        UseCaseContext context, string eventType, SecurityEventOutcome outcome, string? subject, object details, CancellationToken cancellationToken)
    {
        if (!tenant.IsResolved) tenant.Resolve(AccountTenant.Id);
        if (tenant.TenantId != AccountTenant.Id) throw new InvalidOperationException("Account security events belong to the account tenant.");
        using IDisposable control = routing.EnterControlPlane();
        db.SecurityEvents.Add(new SecurityEvent(Guid.NewGuid(), eventType, outcome, subject, null, null, DateTimeOffset.UtcNow,
            string.IsNullOrWhiteSpace(context.User.CorrelationId) ? Guid.NewGuid().ToString("N") : context.User.CorrelationId,
            HashOptional(context.User.RemoteAddress?.ToString()), HashOptional(context.User.Header("User-Agent")),
            JsonSerializer.Serialize(details)));
        await db.SaveChangesAsync(cancellationToken);
    }

    public static string? HashOptional(string? value) => string.IsNullOrWhiteSpace(value)
        ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
