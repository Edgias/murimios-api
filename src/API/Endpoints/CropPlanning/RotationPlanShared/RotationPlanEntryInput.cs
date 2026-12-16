namespace EdgIQ.MurimiOS.API.Endpoints.CropPlanning;

/// <summary>One field and season of a rotation plan. Leave crop empty to plan the field fallow.</summary>
public sealed record RotationPlanEntryInput(Guid FieldId, Guid SeasonId, string? Crop, string? Notes)
{
    internal static global::EdgIQ.MurimiOS.Application.Common.Rotation.RotationPlanEntryRequest[] ToApplication(
        IReadOnlyList<RotationPlanEntryInput>? entries) => entries?.Select(x =>
            new global::EdgIQ.MurimiOS.Application.Common.Rotation.RotationPlanEntryRequest(x.FieldId, x.SeasonId, x.Crop, x.Notes))
        .ToArray() ?? [];
}
