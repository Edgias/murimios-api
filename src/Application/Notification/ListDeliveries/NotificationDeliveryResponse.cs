namespace EdgIQ.MurimiOS.Application.Notification.ListDeliveries;
using NotificationDeliveryStatus = global::EdgIQ.MurimiOS.Domain.NotificationDelivery.NotificationDeliveryStatus;

public sealed record NotificationDeliveryResponse(
    Guid Id,
    string Channel,
    string Category,
    string TemplateKey,
    string RecipientHash,
    Guid? NotificationId,
    string? SubjectType,
    Guid? SubjectId,
    NotificationDeliveryStatus Status,
    int Attempts,
    string? LastError,
    DateTimeOffset RequestedAt,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? DeadLetteredAt);
