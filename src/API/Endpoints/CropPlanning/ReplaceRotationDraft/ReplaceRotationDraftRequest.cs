using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.ReplaceRotationDraft;

public sealed record ReplaceRotationDraftRequest(string? Name, IReadOnlyList<RotationPlanEntryInput>? Entries);
