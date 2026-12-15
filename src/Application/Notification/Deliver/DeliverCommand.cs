using EdgIQ.Dispatcher;

namespace EdgIQ.MurimiOS.Application.Notification.Deliver;

/// <summary>
/// Sends one queued notification delivery. Run by the worker for each claimed
/// <c>Notification.DeliveryRequested</c> outbox message; the outbox owns leases, retries and backoff.
/// </summary>
public sealed record DeliverCommand(
    string OutboxPayload,
    int Attempt,
    int MaximumAttempts,
    DateTimeOffset RetryAt) : IRequest<DeliverResult>;

public enum DeliverOutcome
{
    Sent = 1,
    AlreadyFinal = 2,
    Missing = 3
}

public sealed record DeliverResult(Guid DeliveryId, DeliverOutcome Outcome);
