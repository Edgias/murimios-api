using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.ChangePassword;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ChangePasswordCommand(string Subject, string CurrentPassword, string NewPassword) : IRequest<UseCaseResult>;

public sealed class ChangePasswordHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<ChangePasswordCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ChangePasswordCommand message, CancellationToken cancellationToken)
    {
        AccountOperationResult result = await accounts.ChangePasswordAsync(message.Subject, message.CurrentPassword, message.NewPassword, cancellationToken);
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, result.Succeeded ? "PasswordChanged" : "PasswordChangeFailed",
            result.Succeeded ? SecurityEventOutcome.Succeeded : SecurityEventOutcome.Rejected, message.Subject, new { code = result.ErrorCode }, cancellationToken);
        return result.Succeeded ? UseCaseResults.Ok(new { changed = true, sessionsRevoked = true })
            : AccountMail.Error(400, result.ErrorCode!, "The password was not changed.", result.Errors);
    }
}
