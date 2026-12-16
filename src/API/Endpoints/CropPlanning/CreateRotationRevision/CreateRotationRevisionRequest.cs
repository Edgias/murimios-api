using EdgIQ.MurimiOS.Domain.RotationPlan;

namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning.CreateRotationRevision;

public sealed record CreateRotationRevisionRequest(Guid? Id, string? Name);
