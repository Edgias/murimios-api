using EdgIQ.MurimiOS.Domain.ManagementPractice;

namespace EdgIQ.MurimiOS.Domain.AnalyticsDimensionSnapshot;

/// <summary>
/// The practice a crop zone carried in one category when a projection run captured it. Rows are append-only and
/// belong to the run, so a later retag never changes what an earlier run reported. A crop zone with no row for a
/// category in a run that captured practices is "unspecified" for that category.
/// </summary>
public sealed class AnalyticsPracticeDimension : TenantEntity
{
    private AnalyticsPracticeDimension()
    {
    }

    public AnalyticsPracticeDimension(
        Guid id,
        Guid projectionRunId,
        Guid farmId,
        Guid cropZoneId,
        string category,
        string practiceCode,
        string taxonomyVersion) : base(id)
    {
        if (projectionRunId == Guid.Empty || farmId == Guid.Empty || cropZoneId == Guid.Empty)
        {
            throw new ArgumentException("Projection, farm and crop zone are required.");
        }

        string version = taxonomyVersion?.Trim() ?? string.Empty;
        if (version.Length is 0 or > 60)
        {
            throw new ArgumentException("A taxonomy version between 1 and 60 characters is required.", nameof(taxonomyVersion));
        }

        ProjectionRunId = projectionRunId;
        FarmId = farmId;
        CropZoneId = cropZoneId;
        Category = PracticeTaxonomy.NormalizeCode(category, nameof(category));
        PracticeCode = PracticeTaxonomy.NormalizeCode(practiceCode, nameof(practiceCode));
        TaxonomyVersion = version;
    }

    public Guid ProjectionRunId { get; private set; }

    public Guid FarmId { get; private set; }

    public Guid CropZoneId { get; private set; }

    public string Category { get; private set; } = string.Empty;

    public string PracticeCode { get; private set; } = string.Empty;

    public string TaxonomyVersion { get; private set; } = string.Empty;
}
