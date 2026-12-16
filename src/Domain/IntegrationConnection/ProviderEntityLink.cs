using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.IntegrationConnection;

/// <summary>
/// Remembers which local record a provider object was synced into, and the content hash it had then, so a re-sync
/// of the same window is idempotent and a provider-side correction is recognised instead of duplicated.
/// One row per connection, resource type and provider id. Provider-neutral (John Deere first, CNH next).
/// </summary>
public sealed class ProviderEntityLink : TenantEntity
{
    private ProviderEntityLink() { }

    public ProviderEntityLink(Guid id, Guid connectionId, string resourceType, string externalId, string localEntityType,
        Guid localEntityId, string contentSha256, DateTimeOffset syncedAt) : base(id)
    {
        if (connectionId == Guid.Empty || localEntityId == Guid.Empty) throw new ArgumentException("A connection and local entity are required.");
        ConnectionId = connectionId;
        ResourceType = Text(resourceType, nameof(resourceType), 60).ToLowerInvariant();
        ExternalId = Text(externalId, nameof(externalId), 240);
        LocalEntityType = Text(localEntityType, nameof(localEntityType), 120);
        LocalEntityId = localEntityId;
        ContentSha256 = Sha256(contentSha256);
        FirstSyncedAt = LastSyncedAt = syncedAt.ToUniversalTime();
    }

    public Guid ConnectionId { get; private set; }
    /// <summary>Provider resource kind, for example <c>equipment</c>, <c>boundary</c>, <c>field_operation</c> or <c>task_file_delivery</c>.</summary>
    public string ResourceType { get; private set; } = string.Empty;
    public string ExternalId { get; private set; } = string.Empty;
    public string LocalEntityType { get; private set; } = string.Empty;
    public Guid LocalEntityId { get; private set; }
    public string ContentSha256 { get; private set; } = string.Empty;
    public DateTimeOffset FirstSyncedAt { get; private set; }
    public DateTimeOffset LastSyncedAt { get; private set; }

    public bool Matches(string contentSha256) => ContentSha256.Equals(contentSha256, StringComparison.OrdinalIgnoreCase);

    /// <summary>Points the link at the record that now holds the provider object's latest content.</summary>
    public void Relink(string localEntityType, Guid localEntityId, string contentSha256, DateTimeOffset syncedAt)
    {
        if (localEntityId == Guid.Empty) throw new ArgumentException("A local entity is required.", nameof(localEntityId));
        LocalEntityType = Text(localEntityType, nameof(localEntityType), 120);
        LocalEntityId = localEntityId; ContentSha256 = Sha256(contentSha256); LastSyncedAt = syncedAt.ToUniversalTime();
    }

    /// <summary>Records that the provider object was seen again unchanged.</summary>
    public void Touch(DateTimeOffset syncedAt) => LastSyncedAt = syncedAt.ToUniversalTime();

    private static string Text(string? value, string parameter, int maximum)
    {
        string result = value?.Trim() ?? string.Empty;
        if (result.Length is 0 || result.Length > maximum) throw new ArgumentException($"{parameter} is required and cannot exceed {maximum} characters.", parameter);
        return result;
    }

    private static string Sha256(string? value)
    {
        string result = value?.Trim().ToLowerInvariant() ?? string.Empty;
        if (result.Length != 64 || result.Any(x => !Uri.IsHexDigit(x))) throw new ArgumentException("A hexadecimal SHA-256 digest is required.");
        return result;
    }
}
