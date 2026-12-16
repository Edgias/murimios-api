using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Common.Results;

namespace EdgIQ.MurimiOS.Application.Analytics.CreatePractice;

public sealed record CreatePracticeRequest(Guid? Id, string Category, string Code, string Name, string? Description);

public sealed record CreatePracticeCommand(CreatePracticeRequest request) : IRequest<UseCaseResult>;
