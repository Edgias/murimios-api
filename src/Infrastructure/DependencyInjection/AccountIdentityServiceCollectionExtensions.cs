using EdgIQ.MurimiOS.Application.Common.Authentication;
using EdgIQ.MurimiOS.Infrastructure.Data.Enterprise;
using EdgIQ.MurimiOS.Infrastructure.Identity.Accounts;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EdgIQ.MurimiOS.Infrastructure.DependencyInjection;

public static class AccountIdentityServiceCollectionExtensions
{
    /// <summary>
    /// Registers the ASP.NET Core Identity user store on the control database (after <c>AddMurimiOSTenantRouting</c>) and <see cref="IAccountService"/>.
    /// The host registers the bearer-token scheme named <see cref="AccountService.BearerScheme"/> with
    /// <see cref="AccountIdentityOptions"/> lifetimes. Throws when the configuration is unsafe.
    /// </summary>
    public static AccountIdentityOptions AddMurimiOSAccounts(this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        var settings = new AccountIdentityOptions();
        configuration.GetSection(AccountIdentityOptions.SectionName).Bind(settings);
        settings.Validate(isDevelopment);
        services.AddOptions<AccountIdentityOptions>().Bind(configuration.GetSection(AccountIdentityOptions.SectionName));
        // Users live in the control database, resolved when the context is built (after host configuration is final).
        services.AddDbContext<AccountIdentityDbContext>((provider, options) => AccountIdentityDbContext.ConfigureNpgsql(
            options, provider.GetRequiredService<TenantDatabaseRegistry>().ControlConnectionString));
        services.AddIdentityCore<MurimiUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedEmail = settings.RequireConfirmedEmail;
                options.Password.RequiredLength = settings.PasswordRequiredLength;
                options.Password.RequiredUniqueChars = settings.PasswordRequiredUniqueChars;
                options.Password.RequireDigit = settings.PasswordRequireDigit;
                options.Password.RequireLowercase = settings.PasswordRequireLowercase;
                options.Password.RequireUppercase = settings.PasswordRequireUppercase;
                options.Password.RequireNonAlphanumeric = settings.PasswordRequireNonAlphanumeric;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = settings.LockoutMaxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(settings.LockoutMinutes);
            })
            .AddEntityFrameworkStores<AccountIdentityDbContext>()
            .AddDefaultTokenProviders();
        services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(settings.EmailTokenHours));
        services.AddScoped<IAccountService, AccountService>();
        return settings;
    }
}
