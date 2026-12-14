using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Edgias.MurimiOS.Infrastructure.Platform.Migrations;

/// <inheritdoc />
public partial class AddShapefileSourceCrsAndFieldExternalReference : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "file_warnings_json",
            schema: "imports",
            table: "geospatial_jobs",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'[]'::jsonb");

        migrationBuilder.AddColumn<string>(
            name: "source_crs",
            schema: "imports",
            table: "geospatial_jobs",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "external_reference",
            schema: "farm",
            table: "fields",
            type: "character varying(200)",
            maxLength: 200,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "file_warnings_json",
            schema: "imports",
            table: "geospatial_jobs");

        migrationBuilder.DropColumn(
            name: "source_crs",
            schema: "imports",
            table: "geospatial_jobs");

        migrationBuilder.DropColumn(
            name: "external_reference",
            schema: "farm",
            table: "fields");
    }
}
