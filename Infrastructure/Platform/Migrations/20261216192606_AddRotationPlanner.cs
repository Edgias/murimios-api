using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddRotationPlanner : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "rotation_plans",
            schema: "planning",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                planning_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                farm_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false),
                previous_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                status = table.Column<int>(type: "integer", nullable: false),
                created_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                drafted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                approved_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                superseded_by_plan_id = table.Column<Guid>(type: "uuid", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_rotation_plans", x => x.id);
                table.UniqueConstraint("ak_rotation_plans_tenant_id_id", x => new { x.tenant_id, x.id });
                table.ForeignKey(
                    name: "fk_rotation_plans_farms_tenant_id_farm_id",
                    columns: x => new { x.tenant_id, x.farm_id },
                    principalSchema: "farm",
                    principalTable: "farms",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_rotation_plans_rotation_plans_tenant_id_previous_plan_id",
                    columns: x => new { x.tenant_id, x.previous_plan_id },
                    principalSchema: "planning",
                    principalTable: "rotation_plans",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_rotation_plans_rotation_plans_tenant_id_superseded_by_plan_",
                    columns: x => new { x.tenant_id, x.superseded_by_plan_id },
                    principalSchema: "planning",
                    principalTable: "rotation_plans",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "rotation_rules",
            schema: "planning",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                rule_id = table.Column<Guid>(type: "uuid", nullable: false),
                rule_version = table.Column<int>(type: "integer", nullable: false),
                name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                kind = table.Column<int>(type: "integer", nullable: false),
                severity = table.Column<int>(type: "integer", nullable: false),
                subject_type = table.Column<int>(type: "integer", nullable: false),
                subject = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                following_subject_type = table.Column<int>(type: "integer", nullable: true),
                following_subject = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                seasons = table.Column<int>(type: "integer", nullable: true),
                notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                status = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                ended_by = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_rotation_rules", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "rotation_plan_entries",
            schema: "planning",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                plan_id = table.Column<Guid>(type: "uuid", nullable: false),
                field_id = table.Column<Guid>(type: "uuid", nullable: false),
                season_id = table.Column<Guid>(type: "uuid", nullable: false),
                crop = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_rotation_plan_entries", x => x.id);
                table.ForeignKey(
                    name: "fk_rotation_plan_entries_fields_tenant_id_field_id",
                    columns: x => new { x.tenant_id, x.field_id },
                    principalSchema: "farm",
                    principalTable: "fields",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_rotation_plan_entries_rotation_plans_tenant_id_plan_id",
                    columns: x => new { x.tenant_id, x.plan_id },
                    principalSchema: "planning",
                    principalTable: "rotation_plans",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_rotation_plan_entries_seasons_tenant_id_season_id",
                    columns: x => new { x.tenant_id, x.season_id },
                    principalSchema: "production",
                    principalTable: "seasons",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plan_entries_tenant_id",
            schema: "planning",
            table: "rotation_plan_entries",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plan_entries_tenant_id_field_id",
            schema: "planning",
            table: "rotation_plan_entries",
            columns: new[] { "tenant_id", "field_id" });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plan_entries_tenant_id_plan_id_field_id_season_id",
            schema: "planning",
            table: "rotation_plan_entries",
            columns: new[] { "tenant_id", "plan_id", "field_id", "season_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plan_entries_tenant_id_season_id",
            schema: "planning",
            table: "rotation_plan_entries",
            columns: new[] { "tenant_id", "season_id" });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plans_tenant_id",
            schema: "planning",
            table: "rotation_plans",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plans_tenant_id_farm_id_status",
            schema: "planning",
            table: "rotation_plans",
            columns: new[] { "tenant_id", "farm_id", "status" });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plans_tenant_id_planning_group_id_revision",
            schema: "planning",
            table: "rotation_plans",
            columns: new[] { "tenant_id", "planning_group_id", "revision" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plans_tenant_id_previous_plan_id",
            schema: "planning",
            table: "rotation_plans",
            columns: new[] { "tenant_id", "previous_plan_id" });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_plans_tenant_id_superseded_by_plan_id",
            schema: "planning",
            table: "rotation_plans",
            columns: new[] { "tenant_id", "superseded_by_plan_id" });

        migrationBuilder.CreateIndex(
            name: "ix_rotation_rules_tenant_id",
            schema: "planning",
            table: "rotation_rules",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_rotation_rules_tenant_id_rule_id_active",
            schema: "planning",
            table: "rotation_rules",
            columns: new[] { "tenant_id", "rule_id" },
            unique: true,
            filter: "status = 1");

        migrationBuilder.CreateIndex(
            name: "ix_rotation_rules_tenant_id_rule_id_rule_version",
            schema: "planning",
            table: "rotation_rules",
            columns: new[] { "tenant_id", "rule_id", "rule_version" },
            unique: true);

        // Rule kinds: 1 return interval, 2 forbidden succession, 3 consecutive limit, 4 required break.
        // Return interval and consecutive limit need a season count; succession needs a following subject.
        migrationBuilder.Sql("""
            ALTER TABLE planning.rotation_rules
                ADD CONSTRAINT ck_rotation_rule_enums CHECK (kind BETWEEN 1 AND 4 AND severity BETWEEN 1 AND 2
                    AND subject_type BETWEEN 1 AND 2 AND status BETWEEN 1 AND 3
                    AND (following_subject_type IS NULL OR following_subject_type BETWEEN 1 AND 2)),
                ADD CONSTRAINT ck_rotation_rule_version CHECK (rule_version >= 1),
                ADD CONSTRAINT ck_rotation_rule_following CHECK ((following_subject_type IS NULL) = (following_subject IS NULL)),
                ADD CONSTRAINT ck_rotation_rule_shape CHECK (
                    (kind = 1 AND seasons BETWEEN 2 AND 20 AND following_subject IS NULL)
                    OR (kind = 2 AND seasons IS NULL AND following_subject IS NOT NULL)
                    OR (kind = 3 AND seasons BETWEEN 1 AND 20 AND following_subject IS NULL)
                    OR (kind = 4 AND seasons IS NULL)),
                ADD CONSTRAINT ck_rotation_rule_ended CHECK ((status = 1) = (ended_at IS NULL));
            ALTER TABLE planning.rotation_plans
                ADD CONSTRAINT ck_rotation_plan_status CHECK (status BETWEEN 1 AND 3),
                ADD CONSTRAINT ck_rotation_plan_revision CHECK (revision >= 1);

            DO $rls$
            DECLARE target text;
            BEGIN
                FOREACH target IN ARRAY ARRAY['planning.rotation_rules', 'planning.rotation_plans', 'planning.rotation_plan_entries'] LOOP
                    EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', target);
                    EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', target);
                    EXECUTE format('CREATE POLICY tenant_isolation ON %s USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', target);
                END LOOP;
            END
            $rls$;

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    REVOKE DELETE, TRUNCATE ON planning.rotation_rules, planning.rotation_plans FROM murimios_app;
                    GRANT SELECT, INSERT, UPDATE ON planning.rotation_rules, planning.rotation_plans TO murimios_app;
                    GRANT SELECT, INSERT, UPDATE, DELETE ON planning.rotation_plan_entries TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "rotation_plan_entries",
            schema: "planning");

        migrationBuilder.DropTable(
            name: "rotation_rules",
            schema: "planning");

        migrationBuilder.DropTable(
            name: "rotation_plans",
            schema: "planning");
    }
}
