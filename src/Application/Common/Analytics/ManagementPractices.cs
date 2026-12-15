using EdgIQ.MurimiOS.Application.Common.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Common.Analytics;
using PracticeDerivation = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeDerivation;
using PracticeEvidenceSource = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeEvidenceSource;
using PracticeSuggestion = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeSuggestion;
using PracticeTaxonomy = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTaxonomy;
using WorkOrderStatus = global::EdgIQ.MurimiOS.Domain.WorkOrder.WorkOrderStatus;

/// <summary>A practice a tenant can use: a starter code, or one of the tenant's own.</summary>
public sealed record PracticeCatalogueEntry(
    string Category,
    string Code,
    string Name,
    string? Description,
    bool IsStarter,
    string? TaxonomyVersion);

/// <summary>Practice taxonomy and derivation helpers shared by the practice use cases.</summary>
public static class ManagementPractices
{
    /// <summary>Configuration section for <see cref="PracticeComparisonOptions"/>.</summary>
    public const string OptionsSection = "Analytics:PracticeComparison";

    /// <summary>The starter taxonomy followed by the tenant's own codes, ordered by category and code.</summary>
    public static async Task<PracticeCatalogueEntry[]> LoadCatalogueAsync(IPlatformDbContext db, CancellationToken cancellationToken)
    {
        PracticeCatalogueEntry[] starter = PracticeTaxonomy.StarterPractices
            .Select(x => new PracticeCatalogueEntry(x.Category, x.Code, x.Name, null, true, PracticeTaxonomy.Version))
            .ToArray();
        PracticeCatalogueEntry[] tenant = await db.PracticeDefinitions.AsNoTracking()
            .Select(x => new PracticeCatalogueEntry(x.Category, x.Code, x.Name, x.Description, false, null))
            .ToArrayAsync(cancellationToken);

        return starter.Concat(tenant)
            .OrderBy(x => x.Category, StringComparer.Ordinal)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>The farm that owns a crop zone, through its season, or null when the crop zone does not exist.</summary>
    public static Task<Guid?> FindCropZoneFarmAsync(IPlatformDbContext db, Guid cropZoneId, CancellationToken cancellationToken) =>
        (from zone in db.CropZones
         join season in db.GrowingSeasons on zone.SeasonId equals season.Id
         where zone.Id == cropZoneId
         select (Guid?)season.FarmId).SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Suggestions derived from the crop zone's current field operations and its completed or verified work
    /// orders, using the published <see cref="PracticeDerivation"/> mapping.
    /// </summary>
    public static async Task<IReadOnlyList<PracticeSuggestion>> SuggestAsync(
        IPlatformDbContext db,
        Guid cropZoneId,
        CancellationToken cancellationToken)
    {
        PracticeEvidenceSource[] operations = await db.FieldOperations.AsNoTracking()
            .Where(x => x.CropZoneId == cropZoneId && x.SupersededById == null)
            .Select(x => new PracticeEvidenceSource("field_operation", x.Id, x.OperationType))
            .ToArrayAsync(cancellationToken);
        PracticeEvidenceSource[] workOrders = await db.WorkOrders.AsNoTracking()
            .Where(x => x.CropZoneId == cropZoneId
                && (x.Status == WorkOrderStatus.Completed || x.Status == WorkOrderStatus.Verified))
            .Select(x => new PracticeEvidenceSource("work_order", x.Id, x.WorkType))
            .ToArrayAsync(cancellationToken);

        return PracticeDerivation.Suggest(operations.Concat(workOrders));
    }
}

/// <summary>Settings for the practice comparison query.</summary>
public sealed class PracticeComparisonOptions
{
    /// <summary>Groups with fewer distinct crop zones than this are flagged as low-sample.</summary>
    public int MinimumCropZones { get; set; } = 5;
}
