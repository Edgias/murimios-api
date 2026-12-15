using EdgIQ.MurimiOS.Application.Common.Notifications;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace EdgIQ.MurimiOS.Infrastructure.Notifications;

public enum SmtpSecurity
{
    StartTls = 1,
    SslOnConnect = 2,
    None = 3
}

public sealed class SmtpNotificationOptions
{
    public const string SectionName = "Notifications:Email:Smtp";

    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = "MurimiOS";
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Plain connections are only allowed when <paramref name="isDevelopment"/> is true.</summary>
    public void Validate(bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(Host)) throw new InvalidOperationException("Notifications:Email:Smtp:Host is required.");
        if (Port is < 1 or > 65_535) throw new InvalidOperationException("Notifications:Email:Smtp:Port is invalid.");
        if (!Enum.IsDefined(Security)) throw new InvalidOperationException("Notifications:Email:Smtp:Security is invalid.");
        if (Security == SmtpSecurity.None && !isDevelopment)
            throw new InvalidOperationException("SMTP delivery requires TLS (StartTls or SslOnConnect) outside Development.");
        if (!MailboxAddress.TryParse(FromAddress, out _)) throw new InvalidOperationException("Notifications:Email:Smtp:FromAddress must be an email address.");
        if (string.IsNullOrWhiteSpace(UserName) != string.IsNullOrWhiteSpace(Password))
            throw new InvalidOperationException("SMTP user name and password must be configured together.");
        if (TimeoutSeconds is < 1 or > 300) throw new InvalidOperationException("Notifications:Email:Smtp:TimeoutSeconds must be between 1 and 300.");
    }
}

/// <summary>Seam over the SMTP transport so tests never open a network connection.</summary>
public interface ISmtpTransport
{
    Task SendAsync(MimeMessage message, SmtpNotificationOptions options, CancellationToken cancellationToken);
}

public sealed class MailKitSmtpTransport : ISmtpTransport
{
    public async Task SendAsync(MimeMessage message, SmtpNotificationOptions options, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient { Timeout = checked(options.TimeoutSeconds * 1_000) };
        SecureSocketOptions socket = options.Security switch
        {
            SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
            _ => SecureSocketOptions.None
        };
        await client.ConnectAsync(options.Host, options.Port, socket, cancellationToken);
        if (!string.IsNullOrWhiteSpace(options.UserName))
            await client.AuthenticateAsync(options.UserName, options.Password ?? string.Empty, cancellationToken);
        await client.SendAsync(new MailKit.SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}

public sealed class SmtpNotificationChannel(NotificationTemplateRenderer renderer, SmtpNotificationOptions options, ISmtpTransport transport) : INotificationChannel
{
    public string Name => NotificationChannels.Email;

    public Task SendAsync(NotificationMessage message, CancellationToken cancellationToken)
        => transport.SendAsync(BuildMessage(message), options, cancellationToken);

    public MimeMessage BuildMessage(NotificationMessage message)
    {
        RenderedNotification rendered = renderer.Render(message);
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(options.FromName, options.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.Recipient));
        mime.Subject = rendered.Subject;
        mime.Headers.Add("Auto-Submitted", "auto-generated");
        var body = new BodyBuilder { TextBody = rendered.TextBody, HtmlBody = rendered.HtmlBody };
        mime.Body = body.ToMessageBody();
        return mime;
    }
}
