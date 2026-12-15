namespace EdgIQ.MurimiOS.Application.Common.Notifications;

/// <summary>
/// Encrypts the recipient address and message values between the request that enqueues a delivery
/// and the worker that sends it, so the outbox never holds a raw token or address.
/// </summary>
public interface INotificationPayloadProtector
{
    string Protect(string plaintext);
    string Unprotect(string protectedPayload);
}
