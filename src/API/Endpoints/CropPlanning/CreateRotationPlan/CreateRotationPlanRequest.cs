using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationPlan;

public sealed record CreateRotationPlanRequest(Guid? Id, string Name, IReadOnlyList<RotationPlanEntryInput>? Entries);
