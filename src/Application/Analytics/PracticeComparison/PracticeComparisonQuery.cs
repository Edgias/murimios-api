using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Analytics.PracticeComparison;

/// <summary>
/// Compares crop-zone facts for one metric grouped by the practice each crop zone used in one category.
/// <paramref name="minimumCropZones"/> overrides the configured low-sample threshold for this request.
/// </summary>
public sealed record PracticeComparisonQuery(
    string metricCode,
    string category,
    DateOnly from,
    DateOnly to,
    Guid? farmId,
    string? crop,
    int? minimumCropZones) : IRequest<UseCaseResult>;
