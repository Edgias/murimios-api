using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <summary>
/// Tasks 19 and 20: OAuth connections. Allows connection status 5 (NeedsReconnect), set when a provider refuses the
/// stored OAuth grant; polling stops because scheduling only picks active connections (status 2). No table or model
/// changes: the status is an integer column, so only the check constraint widens.
/// </summary>
public partial class AddOAuthReconnectState : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            ALTER TABLE integrations.connections DROP CONSTRAINT ck_integration_connections_state;
            ALTER TABLE integrations.connections ADD CONSTRAINT ck_integration_connections_state CHECK (
                category BETWEEN 1 AND 9 AND status BETWEEN 1 AND 5 AND health BETWEEN 1 AND 4
                AND (rate_limit_remaining IS NULL OR rate_limit_remaining >= 0)
                AND ((status = 4) = (disabled_at IS NOT NULL AND disabled_by IS NOT NULL)));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            UPDATE integrations.connections SET status = 3 WHERE status = 5;
            ALTER TABLE integrations.connections DROP CONSTRAINT ck_integration_connections_state;
            ALTER TABLE integrations.connections ADD CONSTRAINT ck_integration_connections_state CHECK (
                category BETWEEN 1 AND 9 AND status BETWEEN 1 AND 4 AND health BETWEEN 1 AND 4
                AND (rate_limit_remaining IS NULL OR rate_limit_remaining >= 0)
                AND ((status = 4) = (disabled_at IS NOT NULL AND disabled_by IS NOT NULL)));
            """);
    }
}
