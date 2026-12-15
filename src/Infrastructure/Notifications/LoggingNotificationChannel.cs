using EdgIQ.MurimiOS.Application.Common.Notifications;
using Microsoft.Extensions.Logging;

namespace EdgIQ.MurimiOS.Infrastructure.Notifications;

/// <summary>
/// Development email channel: renders the message and writes it to the log instead of sending it.
/// Sensitive values such as action-link tokens and the recipient address are redacted.
/// </summary>
public sealed class LoggingNotificationChannel(NotificationTemplateRenderer renderer, ILogger<LoggingNotificationChannel> logger) : INotificationChannel
{
    public string Name => NotificationChannels.Email;

    public Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
    {
        RenderedNotification rendered = renderer.Render(message);
        logger.LogInformation(
            "Email (not sent, logging channel) to recipient {RecipientHash} using template {TemplateKey} ({Culture}). Subject: {Subject}{NewLine}{Body}",
            NotificationDeliveryRequests.HashRecipient(message.Recipient),
            message.TemplateKey,
            rendered.Culture,
            message.Redact(rendered.Subject),
            Environment.NewLine,
            message.Redact(rendered.TextBody));
        return Task.CompletedTask;
    }
}
