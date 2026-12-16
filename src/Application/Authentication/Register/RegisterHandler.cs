using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.Register;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record RegisterCommand(string Email, string Password, string DisplayName) : IRequest<UseCaseResult>;

public sealed class RegisterHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    INotificationPayloadProtector protector, IOptions<NotificationLinkOptions> links, UseCaseContext context) : IRequestHandler<RegisterCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(RegisterCommand message, CancellationToken cancellationToken)
    {
        if (!links.Value.IsConfigured) return AccountMail.LinksNotConfigured();
        AccountRegistrationResult result = await accounts.RegisterAsync(message.Email, message.Password, message.DisplayName, cancellationToken);
        if (!result.Outcome.Succeeded)
            return AccountMail.Error(400, result.Outcome.ErrorCode!, "The registration was not accepted.", result.Outcome.Errors);
        if (result.ConfirmationLink is { } link)
            await AccountMail.SendAccountEmailAsync(db, tenant, routing, protector, links.Value, NotificationTemplateKeys.AccountEmailConfirmation,
                links.Value.AccountEmailConfirmationPath, link, cancellationToken);
        if (result.Outcome.Subject is { } subject)
            await AccountSecurityLog.RecordAsync(db, tenant, routing, context, "AccountRegistered", SecurityEventOutcome.Succeeded, subject, new { }, cancellationToken);
        // The same answer whether or not the address already had an account.
        return UseCaseResults.Accepted(value: new { message = "If the address can be registered, a confirmation email is on its way." });
    }
}
