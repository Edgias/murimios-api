using System.Globalization;
using System.Text.Json;
using EdgIQ.MurimiOS.Application.Common.Abstractions;

namespace EdgIQ.MurimiOS.Infrastructure.Integrations.QuickBooks;
using FinanceEntryType = global::EdgIQ.MurimiOS.Domain.FinanceTransaction.FinanceEntryType;

/// <summary>
/// Turns QuickBooks transactions into accounting statement lines that the existing reconciliation use case
/// matches against MurimiOS finance transactions: one line per document (bill, purchase, invoice, sales
/// receipt, payment, bill payment) and one line per expense-debit or income-credit line of a journal entry.
/// Line ids carry the object's SyncToken, so an edited document is imported again as a new version while
/// an unchanged one is never imported twice.
/// </summary>
internal static class QuickBooksStatementMapper
{
    public static readonly string[] SupportedEntities = ["JournalEntry", "Bill", "Purchase", "Invoice", "SalesReceipt", "Payment", "BillPayment"];
    /// <summary>Accrual documents and journals. Payments are opt-in so cash-basis books can use them instead of bills and invoices without double matching.</summary>
    public static readonly string[] DefaultEntities = ["JournalEntry", "Bill", "Purchase", "Invoice", "SalesReceipt"];
    public const string MurimiJournalPrefix = "MOS-";
    public const string MurimiReversalPrefix = "MOR-";

    public sealed record MappedLine(string Currency, AccountingLineValue Line);

    public static IReadOnlyList<MappedLine> Map(string entity, JsonElement item, string homeCurrency,
        IReadOnlyDictionary<string, string> accountClassifications, bool includeMurimiJournals)
    {
        if (item.String("status") is { } status && status.Equals("Deleted", StringComparison.OrdinalIgnoreCase)) return [];
        string? id = item.String("Id");
        if (string.IsNullOrWhiteSpace(id)) return [];
        string version = item.String("SyncToken") ?? "0";
        string currency = (item.Child("CurrencyRef")?.String("value") ?? homeCurrency).ToUpperInvariant();
        DateTimeOffset occurred = Date(item);
        string? number = item.String("DocNumber");
        switch (entity)
        {
            case "JournalEntry":
                if (!includeMurimiJournals && number is not null && (number.StartsWith(MurimiJournalPrefix, StringComparison.OrdinalIgnoreCase)
                    || number.StartsWith(MurimiReversalPrefix, StringComparison.OrdinalIgnoreCase))) return [];
                return JournalLines(item, id, version, currency, occurred, number, accountClassifications);
            case "Bill":
                return Document(currency, $"Bill:{id}:{version}", occurred, FinanceEntryType.Expense, item,
                    FirstLineAccount(item, "AccountBasedExpenseLineDetail") ?? item.Child("APAccountRef")?.String("value") ?? "accounts-payable",
                    number, $"Bill {number ?? id} from {Name(item, "VendorRef")}");
            case "Purchase":
                return Document(currency, $"Purchase:{id}:{version}", occurred, FinanceEntryType.Expense, item,
                    FirstLineAccount(item, "AccountBasedExpenseLineDetail") ?? item.Child("AccountRef")?.String("value") ?? "purchases",
                    number, $"{item.String("PaymentType") ?? "Purchase"} {number ?? id} to {Name(item, "EntityRef")}");
            case "Invoice":
                return Document(currency, $"Invoice:{id}:{version}", occurred, FinanceEntryType.Revenue, item,
                    item.Child("ARAccountRef")?.String("value") ?? "accounts-receivable",
                    number, $"Invoice {number ?? id} to {Name(item, "CustomerRef")}");
            case "SalesReceipt":
                return Document(currency, $"SalesReceipt:{id}:{version}", occurred, FinanceEntryType.Revenue, item,
                    item.Child("DepositToAccountRef")?.String("value") ?? "undeposited-funds",
                    number, $"Sales receipt {number ?? id} to {Name(item, "CustomerRef")}");
            case "Payment":
                return Document(currency, $"Payment:{id}:{version}", occurred, FinanceEntryType.Revenue, item,
                    item.Child("DepositToAccountRef")?.String("value") ?? "undeposited-funds",
                    item.String("PaymentRefNum") ?? number, $"Payment {item.String("PaymentRefNum") ?? id} from {Name(item, "CustomerRef")}");
            case "BillPayment":
                return Document(currency, $"BillPayment:{id}:{version}", occurred, FinanceEntryType.Expense, item,
                    item.Child("CheckPayment")?.Child("BankAccountRef")?.String("value")
                        ?? item.Child("CreditCardPayment")?.Child("CCAccountRef")?.String("value") ?? "bill-payments",
                    number, $"Bill payment {number ?? id} to {Name(item, "VendorRef")}");
            default:
                return [];
        }
    }

    private static IReadOnlyList<MappedLine> Document(string currency, string lineId, DateTimeOffset occurred,
        FinanceEntryType type, JsonElement item, string account, string? reference, string description)
    {
        decimal? total = item.Decimal("TotalAmt");
        if (total is not > 0) return [];
        return [new MappedLine(currency, new AccountingLineValue(lineId, occurred, type, total.Value, Clip(account, 80),
            reference is null ? null : Clip(reference, 160), Clip(description, 1_000)))];
    }

    private static IReadOnlyList<MappedLine> JournalLines(JsonElement item, string id, string version, string currency,
        DateTimeOffset occurred, string? number, IReadOnlyDictionary<string, string> classifications)
    {
        if (item.Child("Line") is not { ValueKind: JsonValueKind.Array } lines) return [];
        var result = new List<MappedLine>();
        foreach (JsonElement line in lines.EnumerateArray())
        {
            JsonElement? detail = line.Child("JournalEntryLineDetail");
            string? account = detail?.Child("AccountRef")?.String("value");
            string? side = detail?.String("PostingType");
            decimal? amount = line.Decimal("Amount");
            if (account is null || side is null || amount is not > 0 || !classifications.TryGetValue(account, out string? classification)) continue;
            FinanceEntryType? type = (classification, side) switch
            {
                ("Expense", "Debit") => FinanceEntryType.Expense,
                ("Revenue", "Credit") => FinanceEntryType.Revenue,
                _ => null
            };
            if (type is null) continue;
            string lineNumber = line.String("Id") ?? (result.Count + 1).ToString(CultureInfo.InvariantCulture);
            string description = line.String("Description") ?? $"Journal {number ?? id} line {lineNumber}";
            result.Add(new MappedLine(currency, new AccountingLineValue($"JournalEntry:{id}:{lineNumber}:{version}", occurred,
                type.Value, amount.Value, Clip(account, 80), number is null ? null : Clip(number, 160), Clip(description, 1_000))));
        }
        return result;
    }

    private static string? FirstLineAccount(JsonElement item, string detailType)
    {
        if (item.Child("Line") is not { ValueKind: JsonValueKind.Array } lines) return null;
        foreach (JsonElement line in lines.EnumerateArray())
            if (line.Child(detailType)?.Child("AccountRef")?.String("value") is { } account) return account;
        return null;
    }

    private static string Name(JsonElement item, string reference) => item.Child(reference)?.String("name") ?? "unknown";

    private static DateTimeOffset Date(JsonElement item)
    {
        if (DateOnly.TryParseExact(item.String("TxnDate"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date))
            return new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        throw new ProviderAdapterException("quickbooks_date_invalid", $"QuickBooks object {item.String("Id")} has no valid TxnDate.", false);
    }

    private static string Clip(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];
}
