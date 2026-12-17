using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Application.AccountingIntegration.Shared;
using AccountingJournalPostingLine = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalPostingLine;
using AccountingJournalSide = global::EdgIQ.MurimiOS.Domain.AccountingLedger.AccountingJournalSide;

/// <summary>
/// Idempotent journal create: the ledger is first searched for the journal's document number, and the create
/// carries a request id derived from it, so a retry, a concurrent push or a crash after the ledger accepted the
/// journal never produces a second entry.
/// </summary>
public static class JournalPublisher
{
    public static async Task<(AccountingJournalReceipt Receipt, bool Created)> PublishAsync(IAccountingLedgerClient client,
        AccountingLedgerSession session, string journalNumber, DateOnly date, string currency, bool sendCurrency, string memo,
        IEnumerable<AccountingJournalPostingLine> lines, bool reverse, CancellationToken cancellationToken)
    {
        AccountingJournalReceipt? existing = await client.FindJournalAsync(session, journalNumber, cancellationToken);
        if (existing is not null) return (existing, false);
        AccountingJournalLineDraft[] drafts = lines.OrderBy(x => x.LineNumber).Select(x => new AccountingJournalLineDraft(x.ExternalAccountId,
            reverse ? (x.Side == AccountingJournalSide.Debit ? AccountingJournalSide.Credit : AccountingJournalSide.Debit) : x.Side,
            x.Amount, reverse ? $"Reversal: {x.Description}" : x.Description)).ToArray();
        var draft = new AccountingJournalDraft(journalNumber, $"murimios-{journalNumber.ToLowerInvariant()}", date, currency, sendCurrency, memo, drafts);
        return (await client.CreateJournalAsync(session, draft, cancellationToken), true);
    }
}
