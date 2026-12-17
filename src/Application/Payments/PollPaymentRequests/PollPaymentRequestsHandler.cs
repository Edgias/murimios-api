using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Payments;
using EdgIQ.MurimiOS.Application.Payments.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Application.Payments.PollPaymentRequests;
using PaymentRequest = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequest;
using PaymentRequestStatus = global::EdgIQ.MurimiOS.Domain.PaymentRequest.PaymentRequestStatus;

public sealed record PollPaymentRequestsCommand : IRequest<PollPaymentRequestsResult>;

/// <param name="Recovered">Requests whose outcome was learned by polling rather than by callback.</param>
public sealed record PollPaymentRequestsResult(int Polled, int Recovered, int Expired);

/// <summary>
/// Asks providers about the current tenant's pending payment requests (task 28), for providers whose callbacks
/// may never arrive. Each request is queried no more often than its provider's declared interval. An outcome
/// found this way is applied exactly as a callback would be, and the callback, if it comes later, is ignored.
/// A request past its expiry is expired, whether or not the provider can be polled.
/// </summary>
public sealed class PollPaymentRequestsHandler(IPlatformDbContext db, ITenantContext tenant, TenantDatabaseRoutingScope routing,
    PaymentProviders providers, TimeProvider time, ILogger<PollPaymentRequestsHandler> logger) : IRequestHandler<PollPaymentRequestsCommand, PollPaymentRequestsResult>
{
    public async Task<PollPaymentRequestsResult> Handle(PollPaymentRequestsCommand message, CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        int polled = 0, recovered = 0, expired = 0;
        using IDisposable control = routing.EnterControlPlane();
        PaymentRequest[] due = await db.PaymentRequests.Where(x => x.Status == PaymentRequestStatus.Pending
            && ((x.NextPollAt != null && x.NextPollAt <= now) || x.ExpiresAt <= now)).OrderBy(x => x.CreatedAt).ToArrayAsync(cancellationToken);
        foreach (PaymentRequest request in due)
        {
            IPaymentProvider? provider = providers.Find(request.Provider);
            TimeSpan? interval = provider?.Capabilities.StatusPollInterval;
            PaymentRequestSnapshot? snapshot = null;
            if (provider is not null && interval is not null)
            {
                try
                {
                    snapshot = await provider.GetPaymentRequestAsync(request.ProviderReference, cancellationToken);
                    polled++;
                }
                catch (PaymentProviderException exception)
                {
                    logger.LogWarning("Status query for payment request {Reference} at {Provider} failed: {Reason}", request.ProviderReference, request.Provider, exception.Message);
                }
            }
            if (snapshot is { State: not PaymentRequestState.Pending } || now >= request.ExpiresAt)
            {
                PaymentRequestSnapshot report = snapshot ?? new PaymentRequestSnapshot(request.ProviderReference, null, PaymentRequestState.Pending,
                    request.Amount, request.Currency, request.ExpiresAt, null, null, null, null, null);
                (bool applied, string detail) = await PaymentSettlement.ApplyRequestAsync(db, request, report, now, cancellationToken);
                if (applied)
                {
                    if (request.Status == PaymentRequestStatus.Expired) expired++;
                    else recovered++;
                    logger.LogInformation("Payment request {Reference} settled by polling: {Detail}", request.ProviderReference, detail);
                }
            }
            else
            {
                request.RecordPoll(now, interval is { } next ? now + next : null);
            }
            await db.SaveChangesAsync(cancellationToken);
        }
        if (polled + expired > 0)
            logger.LogDebug("Polled {Polled} payment request(s) for tenant {TenantId}: {Recovered} recovered, {Expired} expired.", polled, tenant.TenantId, recovered, expired);
        return new PollPaymentRequestsResult(polled, recovered, expired);
    }
}
