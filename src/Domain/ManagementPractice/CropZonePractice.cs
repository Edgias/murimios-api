using EdgIQ.MurimiOS.Domain.Common;

namespace EdgIQ.MurimiOS.Domain.ManagementPractice;

/// <summary>
/// The practice a crop zone (and so its season) used in one category. A crop zone has at most one practice per
/// category, so groups in a practice comparison never overlap.
/// </summary>
public sealed class CropZonePractice : TenantEntity
{
    private CropZonePractice()
    {
    }

    public CropZonePractice(
        Guid id,
        Guid farmId,
        Guid cropZoneId,
        string category,
        string practiceCode,
        PracticeTagSource source,
        string taggedBy,
        DateTimeOffset taggedAt,
        string? notes) : base(id)
    {
        if (farmId == Guid.Empty || cropZoneId == Guid.Empty)
        {
            throw new ArgumentException("Farm and crop zone are required.");
        }

        FarmId = farmId;
        CropZoneId = cropZoneId;
        Category = PracticeTaxonomy.NormalizeCode(category, nameof(category));
        Apply(practiceCode, source, taggedBy, taggedAt, notes);
    }

    public Guid FarmId { get; private set; }

    public Guid CropZoneId { get; private set; }

    public string Category { get; private set; } = string.Empty;

    public string PracticeCode { get; private set; } = string.Empty;

    public PracticeTagSource Source { get; private set; }

    public string TaggedBy { get; private set; } = string.Empty;

    public DateTimeOffset TaggedAt { get; private set; }

    public string? Notes { get; private set; }

    /// <summary>Replaces the practice for this category. Earlier projection runs keep the value they captured.</summary>
    public void Retag(string practiceCode, PracticeTagSource source, string taggedBy, DateTimeOffset taggedAt, string? notes) =>
        Apply(practiceCode, source, taggedBy, taggedAt, notes);

    private void Apply(string practiceCode, PracticeTagSource source, string taggedBy, DateTimeOffset taggedAt, string? notes)
    {
        if (!Enum.IsDefined(source))
        {
            throw new ArgumentException("The tag source is invalid.", nameof(source));
        }

        string actor = taggedBy?.Trim() ?? string.Empty;
        if (actor.Length is 0 or > 240)
        {
            throw new ArgumentException("taggedBy must contain between 1 and 240 characters.", nameof(taggedBy));
        }

        string? note = notes?.Trim();
        if (note?.Length > 1_000)
        {
            throw new ArgumentException("notes cannot exceed 1000 characters.", nameof(notes));
        }

        PracticeCode = PracticeTaxonomy.NormalizeCode(practiceCode, nameof(practiceCode));
        Source = source;
        TaggedBy = actor;
        TaggedAt = taggedAt.ToUniversalTime();
        Notes = string.IsNullOrEmpty(note) ? null : note;
    }
}
