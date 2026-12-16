using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.SignIn;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record SignInCommand(string Email, string Password, string? TwoFactorCode, string? RecoveryCode) : IRequest<UseCaseResult>;

public sealed class SignInHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    UseCaseContext context) : IRequestHandler<SignInCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(SignInCommand message, CancellationToken cancellationToken)
    {
        AccountSignInResult result = await accounts.SignInAsync(new AccountSignInRequest(message.Email ?? "", message.Password ?? "",
            message.TwoFactorCode, message.RecoveryCode, AccountSecurityLog.HashOptional(context.User.RemoteAddress?.ToString()),
            AccountSecurityLog.HashOptional(context.User.Header("User-Agent"))), cancellationToken);
        (string eventType, SecurityEventOutcome outcome, UseCaseResult response) = result.Status switch
        {
            AccountSignInStatus.Succeeded => ("SignInSucceeded", SecurityEventOutcome.Succeeded, UseCaseResults.Ok(result.Tokens)),
            AccountSignInStatus.LockedOut => (result.LockedOutNow ? "AccountLockedOut" : "SignInFailed", SecurityEventOutcome.Rejected,
                AccountMail.Error(401, "locked_out", "The account is temporarily locked after repeated failed attempts.")),
            AccountSignInStatus.EmailNotConfirmed => ("SignInFailed", SecurityEventOutcome.Rejected,
                AccountMail.Error(403, "email_not_confirmed", "Confirm the email address before signing in.")),
            AccountSignInStatus.PasswordResetRequired => ("SignInFailed", SecurityEventOutcome.Rejected,
                AccountMail.Error(403, "password_reset_required", "Reset the password before signing in.")),
            AccountSignInStatus.TwoFactorRequired => ("MfaChallenged", SecurityEventOutcome.Rejected,
                AccountMail.Error(401, "mfa_code_required", "Enter a code from the authenticator app or a recovery code.")),
            AccountSignInStatus.InvalidTwoFactorCode => ("MfaFailed", SecurityEventOutcome.Rejected,
                AccountMail.Error(401, "mfa_code_invalid", "The authentication code is not valid.")),
            _ => ("SignInFailed", SecurityEventOutcome.Rejected, AccountMail.Error(401, "invalid_credentials", "The email address or password is incorrect."))
        };
        await AccountSecurityLog.RecordAsync(db, tenant, routing, context, eventType, outcome, result.Subject,
            result.Tokens is { } tokens ? new { sessionId = tokens.SessionId, mfa = tokens.MfaSatisfied } : new { reason = result.Status.ToString() },
            cancellationToken);
        return response;
    }
}
