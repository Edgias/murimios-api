namespace EdgIQ.MurimiOS.API.Endpoints.Production.TagCropZonePractice;

public sealed record TagCropZonePracticeRequest(string PracticeCode, string? Notes, bool AcceptSuggestion = false);
