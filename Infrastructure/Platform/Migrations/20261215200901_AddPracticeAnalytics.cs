using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddPracticeAnalytics : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "practice_taxonomy_version",
            schema: "analytics",
            table: "projection_runs",
            type: "character varying(60)",
            maxLength: 60,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "crop_zone_practices",
            schema: "production",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                crop_zone_id = table.Column<Guid>(type: "uuid", nullable: false),
                category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                practice_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                source = table.Column<int>(type: "integer", nullable: false),
                tagged_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                tagged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_crop_zone_practices", x => x.id);
                table.ForeignKey(
                    name: "fk_crop_zone_practices_crop_zones_tenant_id_crop_zone_id",
                    columns: x => new { x.tenant_id, x.crop_zone_id },
                    principalSchema: "production",
                    principalTable: "crop_zones",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_crop_zone_practices_farms_tenant_id_farm_id",
                    columns: x => new { x.tenant_id, x.farm_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "practice_definitions",
            schema: "production",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                created_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_practice_definitions", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "practice_dimensions",
            schema: "analytics",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                projection_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                crop_zone_id = table.Column<Guid>(type: "uuid", nullable: false),
                category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                practice_code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                taxonomy_version = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_practice_dimensions", x => x.id);
                table.ForeignKey(
                    name: "fk_practice_dimensions_farms_tenant_id_farm_id",
                    columns: x => new { x.tenant_id, x.farm_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_practice_dimensions_projection_runs_tenant_id_projection_ru",
                    columns: x => new { x.tenant_id, x.projection_run_id },
                    principalSchema: "analytics",
                    principalTable: "projection_runs",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_crop_zone_practices_tenant_id",
            schema: "production",
            table: "crop_zone_practices",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_crop_zone_practices_tenant_id_crop_zone_id_category",
            schema: "production",
            table: "crop_zone_practices",
            columns: new[] { "tenant_id", "crop_zone_id", "category" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_crop_zone_practices_tenant_id_farm_id_category_practice_code",
            schema: "production",
            table: "crop_zone_practices",
            columns: new[] { "tenant_id", "farm_id", "category", "practice_code" });

        migrationBuilder.CreateIndex(
            name: "ix_practice_definitions_tenant_id",
            schema: "production",
            table: "practice_definitions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_practice_definitions_tenant_id_category_code",
            schema: "production",
            table: "practice_definitions",
            columns: new[] { "tenant_id", "category", "code" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_practice_dimensions_tenant_id",
            schema: "analytics",
            table: "practice_dimensions",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_practice_dimensions_tenant_id_category_practice_code",
            schema: "analytics",
            table: "practice_dimensions",
            columns: new[] { "tenant_id", "category", "practice_code" });

        migrationBuilder.CreateIndex(
            name: "ix_practice_dimensions_tenant_id_farm_id",
            schema: "analytics",
            table: "practice_dimensions",
            columns: new[] { "tenant_id", "farm_id" });

        migrationBuilder.CreateIndex(
            name: "ix_practice_dimensions_tenant_id_projection_run_id_crop_zone_i",
            schema: "analytics",
            table: "practice_dimensions",
            columns: new[] { "tenant_id", "projection_run_id", "crop_zone_id", "category" },
            unique: true);

        migrationBuilder.Sql("""
            ALTER TABLE production.crop_zone_practices
                ADD CONSTRAINT ck_crop_zone_practice_source CHECK (source BETWEEN 1 AND 2),
                ADD CONSTRAINT ck_crop_zone_practice_codes CHECK (category ~ '^[a-z][a-z0-9_]{1,59}$' AND practice_code ~ '^[a-z][a-z0-9_]{1,59}$');
            ALTER TABLE production.practice_definitions
                ADD CONSTRAINT ck_practice_definition_codes CHECK (category ~ '^[a-z][a-z0-9_]{1,59}$' AND code ~ '^[a-z][a-z0-9_]{1,59}$');
            ALTER TABLE analytics.practice_dimensions
                ADD CONSTRAINT ck_practice_dimension_codes CHECK (category ~ '^[a-z][a-z0-9_]{1,59}$' AND practice_code ~ '^[a-z][a-z0-9_]{1,59}$');

            CREATE TRIGGER practice_dimensions_immutable BEFORE UPDATE OR DELETE ON analytics.practice_dimensions
                FOR EACH ROW EXECUTE FUNCTION platform.guard_immutable_projection_record();

            DO $rls$
            DECLARE target text;
            BEGIN
                FOREACH target IN ARRAY ARRAY['production.crop_zone_practices', 'production.practice_definitions', 'analytics.practice_dimensions'] LOOP
                    EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', target);
                    EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', target);
                    EXECUTE format('CREATE POLICY tenant_isolation ON %s USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', target);
                END LOOP;
            END
            $rls$;

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT SELECT, INSERT, UPDATE, DELETE ON production.crop_zone_practices, production.practice_definitions TO murimios_app;
                    GRANT SELECT, INSERT ON analytics.practice_dimensions TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS practice_dimensions_immutable ON analytics.practice_dimensions;
            """);

        migrationBuilder.DropTable(
            name: "crop_zone_practices",
            schema: "production");

        migrationBuilder.DropTable(
            name: "practice_definitions",
            schema: "production");

        migrationBuilder.DropTable(
            name: "practice_dimensions",
            schema: "analytics");

        migrationBuilder.DropColumn(
            name: "practice_taxonomy_version",
            schema: "analytics",
            table: "projection_runs");
    }
}
