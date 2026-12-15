using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.Refresh;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record RefreshCommand(string RefreshToken) : IRequest<UseCaseResult>;

public sealed class RefreshHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<RefreshCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RefreshCommand message, CancellationToken cancellationToken)
    {
        AccountRefreshResult result = await accounts.RefreshAsync(message.RefreshToken, cancellationToken);
        if (result.Status == AccountRefreshStatus.Succeeded) return UseCaseResults.Ok(result.Tokens);
        if (result.Subject is not null)
            await AccountSecurityLog.RecordAsync(db, tenant, routing, context,
                result.Status == AccountRefreshStatus.ReuseDetected ? "RefreshTokenReused" : "RefreshRejected",
                SecurityEventOutcome.Rejected, result.Subject, new { sessionId = result.SessionId, reason = result.Status.ToString() }, cancellationToken);
        return result.Status switch
        {
            AccountRefreshStatus.Expired => AccountMail.Error(401, "refresh_expired", "The session has expired; sign in again."),
            AccountRefreshStatus.SessionRevoked or AccountRefreshStatus.ReuseDetected => AccountMail.Error(401, "session_revoked", "The session has ended; sign in again."),
            _ => AccountMail.Error(401, "refresh_invalid", "The refresh token is not valid.")
        };
    }
}
