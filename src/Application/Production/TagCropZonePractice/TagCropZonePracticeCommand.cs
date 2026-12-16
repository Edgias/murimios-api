using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Production.TagCropZonePractice;

/// <summary>
/// Sets the crop zone's practice for one category. Set <paramref name="AcceptSuggestion"/> when the user is
/// accepting the derived suggestion; it is rejected unless the suggestion currently points to that code.
/// </summary>
public sealed record TagCropZonePracticeRequest(string PracticeCode, string? Notes, bool AcceptSuggestion = false);

public sealed record TagCropZonePracticeCommand(Guid cropZoneId, string category, TagCropZonePracticeRequest request)
    : IRequest<UseCaseResult>;
