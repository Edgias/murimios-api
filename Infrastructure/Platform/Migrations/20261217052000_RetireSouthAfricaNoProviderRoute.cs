using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <summary>
/// Owner decision (2026-12-17): South Africa is billed through Stripe from launch. Retires the
/// "no payment provider" route that 20261217040538 seeded for ZA, so ZA tenants fall back to the
/// platform default provider (<c>Payments:Provider</c>, Stripe in production). Data only; the route
/// stays in the history as retired, as the append-only trigger requires.
/// </summary>
public partial class RetireSouthAfricaNoProviderRoute : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            UPDATE saas.payment_routes
            SET retired_at = now(),
                retired_by = 'migration:20261217052000',
                retired_reason = 'Owner decision: South Africa uses the platform default provider (Stripe) from launch.'
            WHERE country_code = 'ZA' AND currency IS NULL AND provider IS NULL AND retired_at IS NULL
                AND created_by = 'migration:20261217040538';
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Routes are append-only, so Down adds a fresh no-provider route instead of un-retiring the old one.
        migrationBuilder.Sql("""
            INSERT INTO saas.payment_routes (id, country_code, currency, provider, reason, created_at, created_by)
            SELECT gen_random_uuid(), 'ZA', NULL, NULL,
                'Restored by rolling back 20261217052000: no payment provider for South Africa.',
                now(), 'migration:20261217052000'
            WHERE NOT EXISTS (SELECT 1 FROM saas.payment_routes WHERE country_code = 'ZA' AND currency IS NULL AND retired_at IS NULL);
            """);
    }
}
