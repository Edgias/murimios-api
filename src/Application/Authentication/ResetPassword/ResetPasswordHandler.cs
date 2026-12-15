using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.ResetPassword;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ResetPasswordCommand(string Token, string NewPassword) : IRequest<UseCaseResult>;

public sealed class ResetPasswordHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<ResetPasswordCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ResetPasswordCommand message, CancellationToken cancellationToken)
    {
        AccountOperationResult result = await accounts.ResetPasswordAsync(message.Token, message.NewPassword, cancellationToken);
        if (!result.Succeeded) return AccountMail.Error(400, result.ErrorCode!, "The password was not reset.", result.Errors);
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, "PasswordReset", SecurityEventOutcome.Succeeded, result.Subject, new { }, cancellationToken);
        return UseCaseResults.Ok(new { reset = true });
    }
}
