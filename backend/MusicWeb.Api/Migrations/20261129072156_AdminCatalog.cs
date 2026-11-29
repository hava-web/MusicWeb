using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261129072156_AdminCatalog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "image_key",
            table: "genres",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "is_verified",
            table: "artists",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        // Genre names are unique ignoring case (spec 2). EF cannot model an expression index.
        migrationBuilder.Sql("CREATE UNIQUE INDEX ix_genres_name_lower ON genres (lower(name));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS ix_genres_name_lower;");

        migrationBuilder.DropColumn(
            name: "image_key",
            table: "genres");

        migrationBuilder.DropColumn(
            name: "is_verified",
            table: "artists");
    }
}
