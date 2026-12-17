using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.AccountingLedger;

/// <summary>
/// Maps a MurimiOS cost centre, finance category, or the balancing side of a journal to an account in an
/// external ledger reached through one integration connection. Mappings are per connection, so a second
/// accounting product (or a second company) keeps its own.
/// </summary>
public sealed class AccountingAccountMapping : TenantEntity
{
    public const string ClearingKey = "DEFAULT";

    private AccountingAccountMapping() { }

    public AccountingAccountMapping(Guid id, Guid connectionId, AccountingMappingKind kind, Guid? costCentreId,
        string? category, string externalAccountId, string externalAccountName, string? externalAccountType,
        DateTimeOffset at, string actor) : base(id)
    {
        if (connectionId == Guid.Empty) throw new ArgumentException("A connection is required.", nameof(connectionId));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (costCentreId == Guid.Empty) throw new ArgumentException("An optional cost centre id must be non-empty.", nameof(costCentreId));
        ConnectionId = connectionId; Kind = kind;
        switch (kind)
        {
            case AccountingMappingKind.CostCentre:
                if (costCentreId is null || !string.IsNullOrWhiteSpace(category))
                    throw new ArgumentException("A cost centre mapping needs a cost centre and no category.");
                CostCentreId = costCentreId; MappingKey = costCentreId.Value.ToString("N");
                break;
            case AccountingMappingKind.Category:
                if (costCentreId is not null) throw new ArgumentException("A category mapping cannot name a cost centre.");
                Category = NormalizeCategory(category); MappingKey = Category;
                break;
            default:
                if (costCentreId is not null || !string.IsNullOrWhiteSpace(category))
                    throw new ArgumentException("The clearing mapping names neither a cost centre nor a category.");
                MappingKey = ClearingKey;
                break;
        }
        CreatedAt = at.ToUniversalTime(); CreatedBy = Required(actor, nameof(actor), 240);
        Remap(externalAccountId, externalAccountName, externalAccountType, at, actor);
    }

    public Guid ConnectionId { get; private set; }
    public AccountingMappingKind Kind { get; private set; }
    public string MappingKey { get; private set; } = string.Empty;
    public Guid? CostCentreId { get; private set; }
    public string? Category { get; private set; }
    public string ExternalAccountId { get; private set; } = string.Empty;
    public string ExternalAccountName { get; private set; } = string.Empty;
    public string? ExternalAccountType { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTimeOffset ChangedAt { get; private set; }
    public string ChangedBy { get; private set; } = string.Empty;

    public void Remap(string externalAccountId, string externalAccountName, string? externalAccountType, DateTimeOffset at, string actor)
    {
        ExternalAccountId = Required(externalAccountId, nameof(externalAccountId), 80);
        ExternalAccountName = Required(externalAccountName, nameof(externalAccountName), 240);
        string? type = externalAccountType?.Trim();
        if (type?.Length > 80) throw new ArgumentException("The account type cannot exceed 80 characters.", nameof(externalAccountType));
        ExternalAccountType = string.IsNullOrEmpty(type) ? null : type;
        ChangedAt = at.ToUniversalTime(); ChangedBy = Required(actor, nameof(actor), 240);
    }

    /// <summary>Categories compare case-insensitively, so the key is the trimmed upper-case text.</summary>
    public static string NormalizeCategory(string? category) => Required(category, nameof(category), 120).ToUpperInvariant();

    private static string Required(string? value, string parameter, int maximum)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximum)
            throw new ArgumentException($"{parameter} is required and cannot exceed {maximum} characters.", parameter);
        return result;
    }
}
