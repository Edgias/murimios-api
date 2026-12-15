using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.NotificationDelivery;

/// <summary>Append-only status history for a notification delivery.</summary>
public sealed class NotificationDeliveryEvent : TenantEntity
{
    private NotificationDeliveryEvent() { }

    public NotificationDeliveryEvent(Guid id, Guid deliveryId, NotificationDeliveryStatus status, int attempt, string? error, DateTimeOffset occurredAt) : base(id)
    {
        if (deliveryId == Guid.Empty) throw new ArgumentException("A delivery id is required.", nameof(deliveryId));
        if (!Enum.IsDefined(status)) throw new ArgumentOutOfRangeException(nameof(status));
        if (attempt < 0) throw new ArgumentOutOfRangeException(nameof(attempt));
        DeliveryId = deliveryId;
        Status = status;
        Attempt = attempt;
        string? normalized = error?.Trim();
        Error = string.IsNullOrEmpty(normalized) ? null : normalized[..Math.Min(normalized.Length, 2_000)];
        OccurredAt = occurredAt.ToUniversalTime();
    }

    public Guid DeliveryId { get; private set; }
    public NotificationDeliveryStatus Status { get; private set; }
    public int Attempt { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    public static NotificationDeliveryEvent Requested(NotificationDelivery delivery)
        => new(Guid.NewGuid(), delivery.Id, NotificationDeliveryStatus.Pending, 0, null, delivery.RequestedAt);

    internal static NotificationDeliveryEvent For(NotificationDelivery delivery, int attempt, string? error, DateTimeOffset at)
        => new(Guid.NewGuid(), delivery.Id, delivery.Status, attempt, error, at);
}
