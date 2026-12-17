using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.PaymentRequest;
using TenantAccount = global::EdgIQ.MurimiOS.Domain.TenantAccount.TenantAccount;

public enum PaymentRequestStatus { Pending = 1, Succeeded = 2, Failed = 3, Expired = 4 }

public enum PaymentRequestPurpose
{
    /// <summary>First payment for a plan; the subscription starts when it succeeds.</summary>
    InitialSubscription = 1,
    /// <summary>Payment of a renewal invoice issued by MurimiOS at period end.</summary>
    Renewal = 2
}

/// <summary>
/// One pay-by-approval request for an invoice at a provider without automatic recurring charges (task 28),
/// for example a mobile money prompt. It stays with the provider it was issued at even if the tenant's provider
/// changes. Its outcome arrives by webhook or by polling; the first terminal state wins and later reports are
/// ignored. The amount the provider charged and settled is recorded beside the invoice amount, never merged.
/// </summary>
public sealed class PaymentRequest : TenantEntity
{
    private PaymentRequest() { }

    public PaymentRequest(Guid id, string provider, Guid invoiceId, Guid? subscriptionId, Guid? planVersionId, PaymentRequestPurpose purpose,
        string providerReference, decimal amount, string currency, DateTimeOffset createdAt, DateTimeOffset expiresAt, string? approvalUrl,
        DateTimeOffset? nextPollAt) : base(id)
    {
        if (invoiceId == Guid.Empty || subscriptionId == Guid.Empty || planVersionId == Guid.Empty || !Enum.IsDefined(purpose))
            throw new ArgumentException("Payment request invoice, subscription, plan or purpose is invalid.");
        if (purpose == PaymentRequestPurpose.InitialSubscription && planVersionId is null)
            throw new ArgumentException("A first payment must name the plan version it buys.");
        if (purpose == PaymentRequestPurpose.Renewal && subscriptionId is null)
            throw new ArgumentException("A renewal payment must name its subscription.");
        if (amount <= 0 || expiresAt <= createdAt) throw new ArgumentException("Payment request amount or expiry is invalid.");
        Provider = TenantAccount.Code(provider, 40);
        InvoiceId = invoiceId;
        SubscriptionId = subscriptionId;
        PlanVersionId = planVersionId;
        Purpose = purpose;
        ProviderReference = TenantAccount.Text(providerReference, 200);
        Amount = amount;
        Currency = TenantAccount.Currency(currency);
        CreatedAt = createdAt.ToUniversalTime();
        ExpiresAt = expiresAt.ToUniversalTime();
        ApprovalUrl = string.IsNullOrWhiteSpace(approvalUrl) ? null : TenantAccount.Text(approvalUrl, 2_000);
        NextPollAt = nextPollAt?.ToUniversalTime();
        Status = PaymentRequestStatus.Pending;
    }

    public string Provider { get; private set; } = "";
    public Guid InvoiceId { get; private set; }
    public Guid? SubscriptionId { get; private set; }
    public Guid? PlanVersionId { get; private set; }
    public PaymentRequestPurpose Purpose { get; private set; }
    public string ProviderReference { get; private set; } = "";
    public string? ApprovalUrl { get; private set; }
    public PaymentRequestStatus Status { get; private set; }
    /// <summary>The invoice amount and currency requested.</summary>
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? NextPollAt { get; private set; }
    public int PollCount { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public decimal? ChargedAmount { get; private set; }
    public string? ChargedCurrency { get; private set; }
    public decimal? SettledAmount { get; private set; }
    public string? SettledCurrency { get; private set; }
    public string? FailureReason { get; private set; }

    public bool IsPending => Status == PaymentRequestStatus.Pending;

    /// <summary>Records a status query that found nothing new and schedules the next one.</summary>
    public void RecordPoll(DateTimeOffset at, DateTimeOffset? nextPollAt)
    {
        if (!IsPending) throw new InvalidOperationException("Only a pending payment request is polled.");
        PollCount++;
        NextPollAt = nextPollAt?.ToUniversalTime();
    }

    public void Succeed(DateTimeOffset at, decimal? chargedAmount, string? chargedCurrency, decimal? settledAmount, string? settledCurrency)
    {
        Finish(PaymentRequestStatus.Succeeded, at, null);
        if (chargedAmount is { } charged)
        {
            if (charged < 0) throw new ArgumentException("A charged amount cannot be negative.");
            ChargedAmount = charged;
            ChargedCurrency = TenantAccount.Currency(chargedCurrency ?? Currency);
        }
        if (settledAmount is { } settled)
        {
            if (settled < 0) throw new ArgumentException("A settled amount cannot be negative.");
            SettledAmount = settled;
            SettledCurrency = TenantAccount.Currency(settledCurrency ?? ChargedCurrency ?? Currency);
        }
    }

    public void Fail(DateTimeOffset at, string? reason) => Finish(PaymentRequestStatus.Failed, at, reason ?? "Declined at the payment provider.");

    public void Expire(DateTimeOffset at) => Finish(PaymentRequestStatus.Expired, at, "The payer did not approve the request in time.");

    private void Finish(PaymentRequestStatus status, DateTimeOffset at, string? reason)
    {
        if (!IsPending) throw new InvalidOperationException("The payment request is already finished.");
        Status = status;
        CompletedAt = at.ToUniversalTime();
        FailureReason = reason is null ? null : TenantAccount.Text(reason, 1_000);
        NextPollAt = null;
    }
}
