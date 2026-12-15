using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.VerifyTotp;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record VerifyTotpCommand(string Subject, string Code) : IRequest<UseCaseResult>;

public sealed class VerifyTotpHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<VerifyTotpCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(VerifyTotpCommand message, CancellationToken cancellationToken)
    {
        AccountRecoveryCodesResult result = await accounts.VerifyTotpEnrolmentAsync(message.Subject, message.Code, cancellationToken);
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, result.Succeeded ? "MfaEnabled" : "MfaEnrolmentFailed",
            result.Succeeded ? SecurityEventOutcome.Succeeded : SecurityEventOutcome.Rejected, message.Subject, new { code = result.ErrorCode }, cancellationToken);
        return result.Succeeded
            ? UseCaseResults.Ok(new { enabled = true, recoveryCodes = result.RecoveryCodes, signInAgain = true })
            : AccountMail.Error(result.ErrorCode == "mfa_code_invalid" ? 400 : 409, result.ErrorCode!, "The authenticator was not enabled.");
    }
}
