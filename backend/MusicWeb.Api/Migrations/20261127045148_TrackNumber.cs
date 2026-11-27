using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261127045148_TrackNumber : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "track_number",
            table: "tracks",
            type: "integer",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "track_number",
            table: "tracks");
    }
}
