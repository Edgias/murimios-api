using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.NotificationDelivery;

public enum NotificationDeliveryStatus
{
    Pending = 1,
    Sent = 2,
    RetryScheduled = 3,
    DeadLettered = 4
}

/// <summary>
/// One message sent, or being sent, to one recipient on one channel. Recipient addresses and
/// message values are never stored here: only a hash of the address and the template key.
/// </summary>
public sealed class NotificationDelivery : TenantEntity
{
    private NotificationDelivery() { }

    public NotificationDelivery(
        Guid id,
        Guid outboxMessageId,
        string channel,
        string category,
        string templateKey,
        string recipientHash,
        Guid? notificationId,
        Guid? recipientMembershipId,
        string? subjectType,
        Guid? subjectId,
        DateTimeOffset requestedAt) : base(id)
    {
        if (outboxMessageId == Guid.Empty) throw new ArgumentException("An outbox message id is required.", nameof(outboxMessageId));
        if (notificationId == Guid.Empty || recipientMembershipId == Guid.Empty || subjectId == Guid.Empty)
            throw new ArgumentException("Optional identifiers must be non-empty when supplied.");
        if (subjectId is not null && string.IsNullOrWhiteSpace(subjectType))
            throw new ArgumentException("A subject type is required when a subject id is supplied.", nameof(subjectType));
        string hash = recipientHash?.Trim().ToLowerInvariant() ?? string.Empty;
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new ArgumentException("A SHA-256 recipient hash is required.", nameof(recipientHash));

        OutboxMessageId = outboxMessageId;
        Channel = Key(channel, nameof(channel), 40);
        Category = Key(category, nameof(category), 120);
        TemplateKey = Key(templateKey, nameof(templateKey), 120);
        RecipientHash = hash;
        NotificationId = notificationId;
        RecipientMembershipId = recipientMembershipId;
        SubjectType = subjectType?.Trim() is { Length: > 0 } type ? Text(type, nameof(subjectType), 120) : null;
        SubjectId = subjectId;
        RequestedAt = requestedAt.ToUniversalTime();
        Status = NotificationDeliveryStatus.Pending;
    }

    public Guid OutboxMessageId { get; private set; }
    public string Channel { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public string TemplateKey { get; private set; } = string.Empty;
    public string RecipientHash { get; private set; } = string.Empty;
    public Guid? NotificationId { get; private set; }
    public Guid? RecipientMembershipId { get; private set; }
    public string? SubjectType { get; private set; }
    public Guid? SubjectId { get; private set; }
    public NotificationDeliveryStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset? LastAttemptAt { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public DateTimeOffset? SentAt { get; private set; }
    public DateTimeOffset? DeadLetteredAt { get; private set; }

    public bool IsFinal => Status is NotificationDeliveryStatus.Sent or NotificationDeliveryStatus.DeadLettered;

    public NotificationDeliveryEvent RecordSent(int attempt, DateTimeOffset at)
    {
        EnsureOpen(attempt);
        Attempts = attempt;
        Status = NotificationDeliveryStatus.Sent;
        LastAttemptAt = at.ToUniversalTime();
        SentAt = LastAttemptAt;
        NextAttemptAt = null;
        LastError = null;
        return NotificationDeliveryEvent.For(this, attempt, null, LastAttemptAt.Value);
    }

    public NotificationDeliveryEvent RecordFailure(int attempt, int maximumAttempts, string error, DateTimeOffset at, DateTimeOffset retryAt)
    {
        EnsureOpen(attempt);
        if (maximumAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maximumAttempts));
        string normalized = string.IsNullOrWhiteSpace(error) ? "Unknown delivery failure." : error.Trim();
        Attempts = attempt;
        LastError = normalized.Length <= 2_000 ? normalized : normalized[..2_000];
        LastAttemptAt = at.ToUniversalTime();
        if (attempt >= maximumAttempts)
        {
            Status = NotificationDeliveryStatus.DeadLettered;
            DeadLetteredAt = LastAttemptAt;
            NextAttemptAt = null;
        }
        else
        {
            Status = NotificationDeliveryStatus.RetryScheduled;
            NextAttemptAt = retryAt.ToUniversalTime();
        }
        return NotificationDeliveryEvent.For(this, attempt, LastError, LastAttemptAt.Value);
    }

    private void EnsureOpen(int attempt)
    {
        if (IsFinal) throw new InvalidOperationException("The delivery has already reached a final state.");
        if (attempt < 1) throw new ArgumentOutOfRangeException(nameof(attempt));
    }

    private static string Key(string value, string parameter, int maximumLength)
        => Text(value, parameter, maximumLength).ToLowerInvariant();

    private static string Text(string value, string parameter, int maximumLength)
    {
        string normalized = value?.Trim() ?? string.Empty;
        if (normalized.Length is 0 || normalized.Length > maximumLength)
            throw new ArgumentException($"{parameter} must contain between 1 and {maximumLength} characters.", parameter);
        return normalized;
    }
}
