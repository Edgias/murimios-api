using EdgIQ.MurimiOS.Domain.Common;



namespace EdgIQ.MurimiOS.Domain.FarmField;

public sealed class FarmField : TenantEntity
{
    private FarmField()
    {
    }

    public FarmField(Guid id, Guid farmId, string name) : base(id)
    {
        if (farmId == Guid.Empty)
        {
            throw new ArgumentException("A farm is required.", nameof(farmId));
        }

        string normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length is 0 or > 200)
        {
            throw new ArgumentException("A field name between 1 and 200 characters is required.", nameof(name));
        }

        FarmId = farmId;
        Name = normalizedName;
    }

    public Guid FarmId { get; private set; }

    public string Name { get; private set; } = string.Empty;

    /// <summary>Identifier of this field in an outside system, such as a Shapefile attribute or a machinery platform.</summary>
    public string? ExternalReference { get; private set; }

    /// <summary>Sets the external reference when the field has none. An existing reference is never overwritten.</summary>
    public bool TryAssignExternalReference(string? externalReference)
    {
        string normalized = externalReference?.Trim() ?? string.Empty;
        if (normalized.Length == 0 || ExternalReference is not null) return false;
        if (normalized.Length > 200)
        {
            throw new ArgumentException("An external reference cannot exceed 200 characters.", nameof(externalReference));
        }

        ExternalReference = normalized;
        return true;
    }
}
