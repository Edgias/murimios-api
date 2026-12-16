using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.AccountingLedger;

/// <summary>
/// Claims one finance transaction for one journal. A transaction is held by at most one live journal per
/// connection; the claim is released when the journal is discarded or reversed, so it can be posted again.
/// </summary>
public sealed class AccountingJournalPostingTransaction : TenantEntity
{
    private AccountingJournalPostingTransaction() { }

    public AccountingJournalPostingTransaction(Guid id, Guid postingId, Guid connectionId, Guid transactionId, decimal signedAmount) : base(id)
    {
        if (postingId == Guid.Empty || connectionId == Guid.Empty || transactionId == Guid.Empty)
            throw new ArgumentException("Posting, connection and transaction are required.");
        if (signedAmount == 0) throw new ArgumentException("A claimed transaction must carry an amount.", nameof(signedAmount));
        PostingId = postingId; ConnectionId = connectionId; TransactionId = transactionId;
        SignedAmount = decimal.Round(signedAmount, 2, MidpointRounding.AwayFromZero);
    }

    public Guid PostingId { get; private set; }
    public Guid ConnectionId { get; private set; }
    public Guid TransactionId { get; private set; }
    public decimal SignedAmount { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }

    public void Release(DateTimeOffset at)
    {
        if (ReleasedAt is not null) throw new InvalidOperationException("The transaction claim is already released.");
        ReleasedAt = at.ToUniversalTime();
    }
}
