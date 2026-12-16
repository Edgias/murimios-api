using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.GetMfa;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record GetMfaQuery(string Subject) : IRequest<UseCaseResult>;

public sealed class GetMfaHandler(IAccountService accounts) : IRequestHandler<GetMfaQuery, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(GetMfaQuery message, CancellationToken cancellationToken) =>
        await accounts.GetMfaStatusAsync(message.Subject, cancellationToken) is { } status ? UseCaseResults.Ok(status) : UseCaseResults.NotFound();
}
