using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.RecoveryCodes;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record RegenerateRecoveryCodesCommand(string Subject, string Code) : IRequest<UseCaseResult>;

public sealed class RegenerateRecoveryCodesHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<RegenerateRecoveryCodesCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RegenerateRecoveryCodesCommand message, CancellationToken cancellationToken)
    {
        AccountRecoveryCodesResult result = await accounts.RegenerateRecoveryCodesAsync(message.Subject, message.Code, cancellationToken);
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, result.Succeeded ? "RecoveryCodesRegenerated" : "MfaFailed",
            result.Succeeded ? SecurityEventOutcome.Succeeded : SecurityEventOutcome.Rejected, message.Subject, new { code = result.ErrorCode }, cancellationToken);
        return result.Succeeded ? UseCaseResults.Ok(new { recoveryCodes = result.RecoveryCodes })
            : AccountMail.Error(result.ErrorCode == "mfa_code_invalid" ? 400 : 409, result.ErrorCode!, "Recovery codes were not regenerated.");
    }
}
