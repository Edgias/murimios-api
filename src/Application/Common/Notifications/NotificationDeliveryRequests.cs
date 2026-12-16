using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Notifications;
using NotificationDelivery = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDelivery;
using NotificationDeliveryEvent = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDeliveryEvent;
using OutboxMessage = global::EdgIQ.MurimiOS.Domain.OutboxMessage.OutboxMessage;

/// <summary>What a use case asks to send. Values named in <see cref="SensitiveKeys"/> are never logged.</summary>
public sealed record NotificationDeliveryRequest(
    string Channel,
    string Category,
    string TemplateKey,
    string Recipient,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyCollection<string> SensitiveKeys,
    string Culture = "en",
    Guid? NotificationId = null,
    Guid? RecipientMembershipId = null,
    string? SubjectType = null,
    Guid? SubjectId = null);

/// <summary>The encrypted part of a delivery request, carried by the outbox message.</summary>
public sealed record NotificationDeliveryEnvelope(
    string Recipient,
    string TemplateKey,
    string Culture,
    Dictionary<string, string> Values,
    string[] SensitiveKeys)
{
    public NotificationMessage ToMessage() => new(Recipient, TemplateKey, Culture, Values, SensitiveKeys);
}

/// <summary>Outbox payload for <see cref="NotificationDeliveryRequests.OutboxType"/>.</summary>
public sealed record NotificationDeliveryOutboxPayload(Guid DeliveryId, string Envelope);

public static class NotificationDeliveryRequests
{
    public const string OutboxType = "Notification.DeliveryRequested";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Adds a pending delivery, its first history event and the outbox message that triggers the worker.
    /// The caller saves them in the same transaction as the business change.
    /// </summary>
    public static NotificationDelivery Enqueue(
        IPlatformDbContext db,
        INotificationPayloadProtector protector,
        Guid tenantId,
        NotificationDeliveryRequest request,
        DateTimeOffset now)
    {
        string recipient = NormalizeAddress(request.Recipient);
        foreach (string key in request.SensitiveKeys)
            if (!request.Values.ContainsKey(key)) throw new ArgumentException($"Sensitive value '{key}' is not in the message values.");
        Guid outboxId = Guid.NewGuid();
        var delivery = new NotificationDelivery(Guid.NewGuid(), outboxId, request.Channel, request.Category, request.TemplateKey,
            HashRecipient(recipient), request.NotificationId, request.RecipientMembershipId, request.SubjectType, request.SubjectId, now);
        var envelope = new NotificationDeliveryEnvelope(recipient, delivery.TemplateKey, request.Culture,
            new Dictionary<string, string>(request.Values), request.SensitiveKeys.ToArray());
        string protectedEnvelope = protector.Protect(JsonSerializer.Serialize(envelope, JsonOptions));
        db.NotificationDeliveries.Add(delivery);
        db.NotificationDeliveryEvents.Add(NotificationDeliveryEvent.Requested(delivery));
        db.OutboxMessages.Add(new OutboxMessage(outboxId, tenantId, OutboxType,
            JsonSerializer.Serialize(new NotificationDeliveryOutboxPayload(delivery.Id, protectedEnvelope), JsonOptions), now));
        return delivery;
    }

    /// <summary>
    /// The culture for e-mails a tenant sends: its regional-settings locale, or English when it has none.
    /// Templates fall back to English when the locale has no translation.
    /// </summary>
    public static async Task<string> TenantCultureAsync(IPlatformDbContext db, CancellationToken cancellationToken) =>
        await db.TenantRegionalSettings.Select(x => x.Locale).SingleOrDefaultAsync(cancellationToken)
        ?? Localization.LocaleFallback.DefaultCulture;

    public static NotificationDeliveryOutboxPayload ReadOutboxPayload(string payload)
        => JsonSerializer.Deserialize<NotificationDeliveryOutboxPayload>(payload, JsonOptions)
            ?? throw new InvalidOperationException("The notification delivery payload is empty.");

    public static NotificationDeliveryEnvelope ReadEnvelope(INotificationPayloadProtector protector, string protectedEnvelope)
        => JsonSerializer.Deserialize<NotificationDeliveryEnvelope>(protector.Unprotect(protectedEnvelope), JsonOptions)
            ?? throw new InvalidOperationException("The notification delivery envelope is empty.");

    /// <summary>
    /// True unless the membership has turned the channel off for the category. A membership without a
    /// stored preference receives every channel.
    /// </summary>
    public static async Task<bool> PreferenceAllowsAsync(
        IPlatformDbContext db, Guid membershipId, string category, string channel, CancellationToken cancellationToken)
    {
        string normalized = category.Trim().ToLowerInvariant();
        var preference = await db.NotificationPreferences
            .Where(x => x.MembershipId == membershipId && x.Category == normalized)
            .Select(x => new { x.InAppEnabled, x.EmailEnabled, x.SmsEnabled })
            .SingleOrDefaultAsync(cancellationToken);
        if (preference is null) return true;
        return channel switch
        {
            NotificationChannels.Email => preference.EmailEnabled,
            _ => throw new ArgumentOutOfRangeException(nameof(channel), $"Unsupported notification channel '{channel}'.")
        };
    }

    public static string HashRecipient(string recipient)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeAddress(recipient))));

    private static string NormalizeAddress(string value)
    {
        string normalized = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (normalized.Length is 0 or > 320) throw new ArgumentException("A recipient address of at most 320 characters is required.", nameof(value));
        return normalized;
    }
}

/// <summary>Raised by the delivery use case after a failed attempt has been recorded. The message is redacted.</summary>
public sealed class NotificationDeliveryFailedException(string message) : Exception(message);
