using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddMachineryTaskApplications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "ak_machinery_task_files_tenant_id_id",
            schema: "connected",
            table: "machinery_task_files",
            columns: new[] { "tenant_id", "id" });

        migrationBuilder.CreateTable(
            name: "machinery_task_applications",
            schema: "connected",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                task_file_id = table.Column<Guid>(type: "uuid", nullable: false),
                external_task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                field_id = table.Column<Guid>(type: "uuid", nullable: false),
                operation_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                inventory_movement_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                applied_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                version = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_machinery_task_applications", x => x.id);
                table.ForeignKey(
                    name: "fk_machinery_task_applications_fields_tenant_id_field_id",
                    columns: x => new { x.tenant_id, x.field_id },
                    principalSchema: "farm",
                    principalTable: "fields",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_machinery_task_applications_machinery_task_files_tenant_id_",
                    columns: x => new { x.tenant_id, x.task_file_id },
                    principalSchema: "connected",
                    principalTable: "machinery_task_files",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_machinery_task_applications_tenant_id",
            schema: "connected",
            table: "machinery_task_applications",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_machinery_task_applications_tenant_id_field_id",
            schema: "connected",
            table: "machinery_task_applications",
            columns: new[] { "tenant_id", "field_id" });

        migrationBuilder.CreateIndex(
            name: "ix_machinery_task_applications_tenant_id_task_file_id_external",
            schema: "connected",
            table: "machinery_task_applications",
            columns: new[] { "tenant_id", "task_file_id", "external_task_id" },
            unique: true);

        migrationBuilder.Sql("""
            ALTER TABLE connected.machinery_task_applications
                ADD CONSTRAINT ck_machinery_task_application_operations CHECK (cardinality(operation_ids) > 0),
                ADD CONSTRAINT ck_machinery_task_application_task_id CHECK (length(btrim(external_task_id)) > 0);

            CREATE TRIGGER machinery_task_applications_immutable BEFORE UPDATE OR DELETE ON connected.machinery_task_applications
                FOR EACH ROW EXECUTE FUNCTION audit.reject_record_mutation();

            ALTER TABLE connected.machinery_task_applications ENABLE ROW LEVEL SECURITY;
            ALTER TABLE connected.machinery_task_applications FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON connected.machinery_task_applications USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

            DO $grant$
            BEGIN
                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'murimios_app') THEN
                    GRANT USAGE ON SCHEMA connected TO murimios_app;
                    GRANT SELECT, INSERT ON connected.machinery_task_applications TO murimios_app;
                END IF;
            END
            $grant$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER IF EXISTS machinery_task_applications_immutable ON connected.machinery_task_applications;
            """);

        migrationBuilder.DropTable(
            name: "machinery_task_applications",
            schema: "connected");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_machinery_task_files_tenant_id_id",
            schema: "connected",
            table: "machinery_task_files");
    }
}
