using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Analytics.PracticeComparison;
using AnalyticsFact = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsFact;
using AnalyticsValueKind = global::EdgIQ.MurimiOS.Domain.AnalyticsProjectionRun.AnalyticsValueKind;
using PracticeTaxonomy = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTaxonomy;

public sealed record PracticeComparisonGroup(
    string PracticeCode,
    string PracticeName,
    bool IsUnspecified,
    string Unit,
    AnalyticsValueKind ValueKind,
    int CropZones,
    int Observations,
    decimal Average,
    decimal Minimum,
    decimal Maximum,
    decimal DataQualityPercent,
    bool LowSample);

public sealed record PracticeComparisonResponse(
    string MetricCode,
    string Category,
    int MinimumCropZones,
    int ExcludedFactsWithoutPracticeDimension,
    PracticeComparisonGroup[] Groups);

/// <summary>
/// Groups current crop-zone facts by the practice captured for each crop zone in the fact's own projection run.
/// Facts from runs that predate practice analytics are counted but left out, rather than shown as unspecified.
/// Organisation scope is applied exactly as in the crop comparison.
/// </summary>
public sealed class PracticeComparisonHandler(
    IPlatformDbContext db,
    IOrganisationScopeAccess scope,
    IOptions<PracticeComparisonOptions> options) : IRequestHandler<PracticeComparisonQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(PracticeComparisonQuery message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.metricCode) || string.IsNullOrWhiteSpace(message.category))
        {
            return Bad("A metric code and a practice category are required.");
        }

        if (message.to < message.from)
        {
            return Bad("The end of the date range cannot precede its start.");
        }

        int minimumCropZones = message.minimumCropZones ?? options.Value.MinimumCropZones;
        if (minimumCropZones < 1)
        {
            return Bad("The minimum number of crop zones must be at least 1.");
        }

        string metricCode = message.metricCode.Trim().ToLowerInvariant();
        string category = message.category.Trim().ToLowerInvariant();

        ResolvedOrganisationScope resolved = await scope.ResolveAsync(cancellationToken);
        IQueryable<AnalyticsFact> query = AnalyticsFacts.CurrentFacts(db)
            .Where(x => x.CropZoneId != null
                && x.MetricCode == metricCode
                && x.PeriodEnd >= message.from
                && x.PeriodStart <= message.to);

        if (message.farmId.HasValue)
        {
            if (!resolved.AllowsFarm(message.farmId.Value))
            {
                return UseCaseResults.NotFound();
            }

            query = query.Where(x => x.FarmId == message.farmId);
        }
        else if (!resolved.IsUnrestricted)
        {
            query = query.Where(x => resolved.FarmIds!.Contains(x.FarmId));
        }

        if (!string.IsNullOrWhiteSpace(message.crop))
        {
            string crop = message.crop.Trim().ToLower();
            query = query.Where(x => x.Crop != null && x.Crop.ToLower() == crop);
        }

        IQueryable<AnalyticsFact> withPractices = query.Where(x => db.AnalyticsProjectionRuns
            .Any(run => run.Id == x.ProjectionRunId && run.PracticeTaxonomyVersion != null));
        int excluded = await query.CountAsync(cancellationToken) - await withPractices.CountAsync(cancellationToken);
        AnalyticsFact[] facts = await withPractices.ToArrayAsync(cancellationToken);

        Guid[] runIds = facts.Select(x => x.ProjectionRunId).Distinct().ToArray();
        var practiceByRunAndZone = (await db.AnalyticsPracticeDimensions.AsNoTracking()
                .Where(x => runIds.Contains(x.ProjectionRunId) && x.Category == category)
                .Select(x => new { x.ProjectionRunId, x.CropZoneId, x.PracticeCode })
                .ToArrayAsync(cancellationToken))
            .ToDictionary(x => (x.ProjectionRunId, x.CropZoneId), x => x.PracticeCode);

        Dictionary<string, string> names = (await ManagementPractices.LoadCatalogueAsync(db, cancellationToken))
            .Where(x => x.Category == category)
            .ToDictionary(x => x.Code, x => x.Name);

        PracticeComparisonGroup[] groups = facts
            .GroupBy(fact => new
            {
                PracticeCode = practiceByRunAndZone.GetValueOrDefault(
                    (fact.ProjectionRunId, fact.CropZoneId!.Value),
                    PracticeTaxonomy.Unspecified),
                fact.Unit,
                fact.ValueKind
            })
            .Select(group =>
            {
                int cropZones = group.Select(x => x.CropZoneId).Distinct().Count();
                bool isUnspecified = group.Key.PracticeCode == PracticeTaxonomy.Unspecified;
                string name = isUnspecified
                    ? "Unspecified"
                    : names.GetValueOrDefault(group.Key.PracticeCode, group.Key.PracticeCode);
                return new PracticeComparisonGroup(
                    group.Key.PracticeCode,
                    name,
                    isUnspecified,
                    group.Key.Unit,
                    group.Key.ValueKind,
                    cropZones,
                    group.Count(),
                    decimal.Round(group.Average(x => x.Value), 4),
                    group.Min(x => x.Value),
                    group.Max(x => x.Value),
                    decimal.Round(group.Average(x => x.DataQualityPercent), 2),
                    cropZones < minimumCropZones);
            })
            .OrderBy(x => x.LowSample)
            .ThenByDescending(x => x.Average)
            .ThenBy(x => x.PracticeCode, StringComparer.Ordinal)
            .ToArray();

        return UseCaseResults.Ok(new PracticeComparisonResponse(metricCode, category, minimumCropZones, excluded, groups));
    }

    private static UseCaseResult Bad(string message) =>
        UseCaseResults.BadRequest(new { code = "practice_comparison_invalid", message });
}
