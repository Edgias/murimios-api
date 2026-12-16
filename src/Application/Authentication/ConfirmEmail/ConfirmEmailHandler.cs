using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.ConfirmEmail;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ConfirmEmailCommand(string Token) : IRequest<UseCaseResult>;

public sealed class ConfirmEmailHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<ConfirmEmailCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ConfirmEmailCommand message, CancellationToken cancellationToken)
    {
        AccountOperationResult result = await accounts.ConfirmEmailAsync(message.Token, cancellationToken);
        if (!result.Succeeded) return AccountMail.Error(400, result.ErrorCode!, result.Errors.FirstOrDefault() ?? "The link is invalid.");
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, "EmailConfirmed", SecurityEventOutcome.Succeeded, result.Subject, new { }, cancellationToken);
        return UseCaseResults.Ok(new { confirmed = true });
    }
}
