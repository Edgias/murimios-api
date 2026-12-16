using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.SignOut;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record SignOutCommand(string Subject, string? SessionId) : IRequest<UseCaseResult>;

public sealed class SignOutHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<SignOutCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(SignOutCommand message, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message.SessionId)) return AccountMail.Error(400, "session_required", "Only MurimiOS-issued sessions can be signed out here.");
        if (await accounts.SignOutAsync(message.Subject, message.SessionId, cancellationToken))
            await AccountSecurityLog.RecordAsync(db, tenant, routing, context, "SignedOut", SecurityEventOutcome.Succeeded, message.Subject,
                new { sessionId = message.SessionId }, cancellationToken);
        return UseCaseResults.NoContent();
    }
}
