using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace EdgIQ.MurimiOS.Infrastructure.Identity.Accounts;

/// <summary>
/// ASP.NET Core Identity user store in the <c>identity</c> schema of the control database. Users are
/// global, not tenant-owned: these tables have no tenant column and no row-level security. Only the
/// API runtime role reads them; the Worker does not use this context. Kept apart from
/// <c>PlatformDbContext</c>, which requires a tenant for every save and whose migration history is frozen.
/// </summary>
public sealed class AccountIdentityDbContext(DbContextOptions<AccountIdentityDbContext> options)
    : IdentityUserContext<MurimiUser, Guid>(options)
{
    public const string Schema = "identity";
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    public DbSet<AccountSession> AccountSessions => Set<AccountSession>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.Entity<MurimiUser>(user =>
        {
            user.ToTable("users");
            user.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            user.Property(x => x.CreatedAt).IsRequired();
            user.Ignore(x => x.Subject);
        });
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<AccountSession>(session =>
        {
            session.ToTable("sessions");
            session.HasKey(x => x.Id);
            session.Property(x => x.Id).ValueGeneratedNever();
            session.Property(x => x.SessionKeyHash).HasMaxLength(64).IsFixedLength().IsRequired();
            session.HasIndex(x => x.SessionKeyHash).IsUnique();
            session.HasIndex(x => new { x.UserId, x.RevokedAt });
            session.Property(x => x.AuthenticationMethods).HasMaxLength(80).IsRequired();
            session.Property(x => x.RemoteAddressHash).HasMaxLength(64).IsFixedLength();
            session.Property(x => x.UserAgentHash).HasMaxLength(64).IsFixedLength();
            session.Property(x => x.RevocationReason).HasMaxLength(200);
            session.Property(x => x.RefreshGeneration).IsConcurrencyToken();
            session.HasOne<MurimiUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    public static void ConfigureNpgsql(DbContextOptionsBuilder options, string connectionString) =>
        // Same plugins as PlatformDbContext on the same connection string: Npgsql shares one data source per
        // connection string, and whichever context builds it first fixes its type mappings. Without NetTopologySuite
        // here, a host that signs a user in before any spatial write breaks geography parameters.
        options.UseNpgsql(connectionString, npgsql => npgsql.UseNetTopologySuite().MigrationsHistoryTable(MigrationsHistoryTable, Schema))
            .UseSnakeCaseNamingConvention();
}

public sealed class DesignTimeAccountIdentityDbContextFactory : IDesignTimeDbContextFactory<AccountIdentityDbContext>
{
    public AccountIdentityDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("MURIMIOS_DB")
            ?? "Host=localhost;Port=55432;Database=murimios;Username=murimios;Password=murimios-dev";
        var options = new DbContextOptionsBuilder<AccountIdentityDbContext>();
        AccountIdentityDbContext.ConfigureNpgsql(options, connectionString);
        return new AccountIdentityDbContext(options.Options);
    }
}
