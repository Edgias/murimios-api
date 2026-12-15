namespace EdgIQ.MurimiOS.API.Endpoints.Analytics.CreatePractice;

public sealed record CreatePracticeRequest(Guid? Id, string Category, string Code, string Name, string? Description);
