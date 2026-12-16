using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddProviderEntityLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "provider_entity_links",
            schema: "integrations",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                resource_type = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                external_id = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                local_entity_type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                local_entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                content_sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                first_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                last_synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_provider_entity_links", x => x.id);
                table.ForeignKey(
                    name: "fk_provider_entity_links_connections_tenant_id_connection_id",
                    columns: x => new { x.tenant_id, x.connection_id },
                    principalSchema: "integrations",
                    principalTable: "connections",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_provider_entity_links_tenant_id",
            schema: "integrations",
            table: "provider_entity_links",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_provider_entity_links_tenant_id_connection_id_resource_type",
            schema: "integrations",
            table: "provider_entity_links",
            columns: new[] { "tenant_id", "connection_id", "resource_type", "external_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_provider_entity_links_tenant_id_local_entity_type_local_ent",
            schema: "integrations",
            table: "provider_entity_links",
            columns: new[] { "tenant_id", "local_entity_type", "local_entity_id" });

        migrationBuilder.Sql("""
            ALTER TABLE integrations.provider_entity_links
                ADD CONSTRAINT ck_provider_entity_links_keys CHECK (length(btrim(resource_type)) > 0 AND length(btrim(external_id)) > 0 AND length(btrim(local_entity_type)) > 0),
                ADD CONSTRAINT ck_provider_entity_links_synced CHECK (last_synced_at >= first_synced_at);

            ALTER TABLE integrations.provider_entity_links ENABLE ROW LEVEL SECURITY;
            ALTER TABLE integrations.provider_entity_links FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON integrations.provider_entity_links USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT USAGE ON SCHEMA integrations TO murimios_app;
                    GRANT SELECT, INSERT, UPDATE ON integrations.provider_entity_links TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "provider_entity_links",
            schema: "integrations");
    }
}
