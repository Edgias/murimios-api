using EdgIQ.MurimiOS.Application.Common.Notifications;
using EdgIQ.MurimiOS.Infrastructure.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

public static class NotificationServiceCollectionExtensions
{
    /// <summary>
    /// Registers what a request needs to queue deliveries: link options and the payload protector.
    /// Data protection must already be configured with the key ring shared with the Worker.
    /// </summary>
    public static IServiceCollection AddNotificationDeliveryRequests(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NotificationLinkOptions>()
            .Bind(configuration.GetSection(NotificationLinkOptions.SectionName))
            .Validate(options => { try { options.Validate(); return true; } catch (InvalidOperationException) { return false; } },
                "Notification link configuration is invalid.")
            .ValidateOnStart();
        services.AddSingleton<INotificationPayloadProtector, DataProtectionNotificationPayloadProtector>();
        return services;
    }

    /// <summary>
    /// Registers the email channel chosen by <c>Notifications:Email:Provider</c>: <c>Logging</c> writes
    /// redacted messages to the log and sends nothing; <c>Smtp</c> sends through the configured server.
    /// </summary>
    public static IServiceCollection AddNotificationChannels(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        services.AddSingleton<NotificationTemplateRenderer>();
        string provider = configuration["Notifications:Email:Provider"] ?? "Logging";
        if (provider.Equals("Smtp", StringComparison.OrdinalIgnoreCase))
        {
            services.AddOptions<SmtpNotificationOptions>()
                .Bind(configuration.GetSection(SmtpNotificationOptions.SectionName))
                .Validate(options => { try { options.Validate(isDevelopment); return true; } catch (InvalidOperationException) { return false; } },
                    "SMTP notification configuration is invalid. Outside Development a host, a from address and TLS are required.")
                .ValidateOnStart();
            services.AddSingleton<ISmtpTransport, MailKitSmtpTransport>();
            services.AddSingleton<INotificationChannel>(sp => new SmtpNotificationChannel(
                sp.GetRequiredService<NotificationTemplateRenderer>(),
                sp.GetRequiredService<IOptions<SmtpNotificationOptions>>().Value,
                sp.GetRequiredService<ISmtpTransport>()));
        }
        else if (provider.Equals("Logging", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<INotificationChannel, LoggingNotificationChannel>();
        }
        else
        {
            throw new InvalidOperationException($"Unsupported Notifications:Email:Provider '{provider}'.");
        }
        return services;
    }
}
