using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Analytics;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.EntityFrameworkCore;

namespace EdgIQ.MurimiOS.Application.Production.ListCropZonePractices;
using PracticeSuggestion = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeSuggestion;
using PracticeTagSource = global::EdgIQ.MurimiOS.Domain.ManagementPractice.PracticeTagSource;

public sealed record CropZonePracticeTagResponse(
    string Category,
    string PracticeCode,
    PracticeTagSource Source,
    string TaggedBy,
    DateTimeOffset TaggedAt,
    string? Notes);

public sealed record PracticeSuggestionEvidenceResponse(string SourceType, Guid SourceId, string Text);

public sealed record PracticeSuggestionCandidateResponse(string Code, PracticeSuggestionEvidenceResponse[] Evidence);

public sealed record PracticeSuggestionResponse(
    string Category,
    string? SuggestedCode,
    bool IsAmbiguous,
    string? TaggedCode,
    PracticeSuggestionCandidateResponse[] Candidates);

public sealed record CropZonePracticesResponse(
    Guid CropZoneId,
    CropZonePracticeTagResponse[] Practices,
    PracticeSuggestionResponse[] Suggestions);

/// <summary>
/// Returns a crop zone's practice tags and, separately, the suggestions derived from its recorded operations.
/// Suggestions are never applied here; a user accepts one through the tag use case.
/// </summary>
public sealed class ListCropZonePracticesHandler(IPlatformDbContext db, IOrganisationScopeAccess scope)
    : IRequestHandler<ListCropZonePracticesQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ListCropZonePracticesQuery message, CancellationToken cancellationToken)
    {
        Guid? farmId = await ManagementPractices.FindCropZoneFarmAsync(db, message.cropZoneId, cancellationToken);
        if (farmId is null || !await scope.CanAccessFarmAsync(farmId.Value, cancellationToken))
        {
            return UseCaseResults.NotFound();
        }

        CropZonePracticeTagResponse[] tags = await db.CropZonePractices.AsNoTracking()
            .Where(x => x.CropZoneId == message.cropZoneId)
            .OrderBy(x => x.Category)
            .Select(x => new CropZonePracticeTagResponse(x.Category, x.PracticeCode, x.Source, x.TaggedBy, x.TaggedAt, x.Notes))
            .ToArrayAsync(cancellationToken);
        Dictionary<string, string> tagged = tags.ToDictionary(x => x.Category, x => x.PracticeCode);

        IReadOnlyList<PracticeSuggestion> suggestions = await ManagementPractices.SuggestAsync(db, message.cropZoneId, cancellationToken);
        PracticeSuggestionResponse[] suggestionResponses = suggestions
            .Select(x => new PracticeSuggestionResponse(
                x.Category,
                x.SuggestedCode,
                x.IsAmbiguous,
                tagged.GetValueOrDefault(x.Category),
                x.Candidates
                    .Select(candidate => new PracticeSuggestionCandidateResponse(
                        candidate.Code,
                        candidate.Evidence
                            .Select(evidence => new PracticeSuggestionEvidenceResponse(evidence.SourceType, evidence.SourceId, evidence.Text))
                            .ToArray()))
                    .ToArray()))
            .ToArray();

        return UseCaseResults.Ok(new CropZonePracticesResponse(message.cropZoneId, tags, suggestionResponses));
    }
}
