using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.EnrolTotp;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record EnrolTotpCommand(string Subject) : IRequest<UseCaseResult>;

public sealed class EnrolTotpHandler(IAccountService accounts) : IRequestHandler<EnrolTotpCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(EnrolTotpCommand message, CancellationToken cancellationToken) =>
        await accounts.BeginTotpEnrolmentAsync(message.Subject, cancellationToken) is { } enrolment
            ? UseCaseResults.Ok(enrolment)
            : AccountMail.Error(409, "mfa_already_enabled", "An authenticator is already enabled. Use recovery to replace it.");
}
