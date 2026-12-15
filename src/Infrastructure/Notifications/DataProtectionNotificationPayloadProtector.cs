using EdgIQ.MurimiOS.Application.Common.Notifications;
using Microsoft.AspNetCore.DataProtection;

namespace EdgIQ.MurimiOS.Infrastructure.Notifications;

/// <summary>
/// Protects queued notification payloads with the key ring that the API and the Worker share
/// (<c>Storage:DataProtectionKeyRoot</c>, application name <c>MurimiOS</c>).
/// </summary>
public sealed class DataProtectionNotificationPayloadProtector(IDataProtectionProvider provider) : INotificationPayloadProtector
{
    private readonly IDataProtector protector = provider.CreateProtector("MurimiOS.NotificationDeliveryPayload.v1");

    public string Protect(string plaintext) => protector.Protect(plaintext);

    public string Unprotect(string protectedPayload) => protector.Unprotect(protectedPayload);
}
