using EdgIQ.Dispatcher;
using EdgIQ.MurimiOS.Application.Authentication.Shared;
using EdgIQ.MurimiOS.Application.Common.Abstractions;
using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Application.Common.Results;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Application.Authentication.ResendConfirmation;
using SecurityEventOutcome = global::EdgIQ.MurimiOS.Domain.SecurityEvent.SecurityEventOutcome;

public sealed record ResendConfirmationCommand(string Email) : IRequest<UseCaseResult>;

public sealed class ResendConfirmationHandler(IAccountService accounts, IPlatformDbContext db, IMutableTenantContext tenant, TenantDatabaseRoutingScope routing,
    INotificationPayloadProtector protector, IOptions<NotificationLinkOptions> links) : IRequestHandler<ResendConfirmationCommand, UseCaseResult>
{
    public async Task<UseCaseResult> Handle(ResendConfirmationCommand message, CancellationToken cancellationToken)
    {
        if (!links.Value.IsConfigured) return AccountMail.LinksNotConfigured();
        if (await accounts.CreateEmailConfirmationLinkAsync(message.Email, cancellationToken) is { } link)
            await AccountMail.SendAccountEmailAsync(db, tenant, routing, protector, links.Value, NotificationTemplateKeys.AccountEmailConfirmation,
                links.Value.AccountEmailConfirmationPath, link, cancellationToken);
        return UseCaseResults.Accepted(value: new { message = "If the address has an unconfirmed account, a confirmation email is on its way." });
    }
}
