using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.ForgotPassword;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ForgotPasswordCommand(string Email) : IRequest<UseCaseResult>;

public sealed class ForgotPasswordHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    INotificationPayloadProtector protector, IOptions<NotificationLinkOptions> links, UseCaseContext context) : IRequestHandler<ForgotPasswordCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ForgotPasswordCommand message, CancellationToken cancellationToken)
    {
        if (!links.Value.IsConfigured) return AccountMail.LinksNotConfigured();
        if (await accounts.CreatePasswordResetLinkAsync(message.Email, cancellationToken) is { } link)
        {
            await AccountMail.SendAccountEmailAsync(db, tenant, routing, protector, links.Value, NotificationTemplateKeys.AccountPasswordReset,
                links.Value.AccountPasswordResetPath, link, cancellationToken);
            await AccountSecurityLog.RecordAsync(db, tenant, routing, context, "PasswordResetRequested", SecurityEventOutcome.Succeeded, link.User.Subject, new { }, cancellationToken);
        }
        return UseCaseResults.Accepted(value: new { message = "If the address has an account, a reset email is on its way." });
    }
}
