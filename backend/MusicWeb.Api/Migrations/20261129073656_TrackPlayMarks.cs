using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261129073656_TrackPlayMarks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "track_play_marks",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                track_id = table.Column<Guid>(type: "uuid", nullable: false),
                last_counted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_track_play_marks", x => new { x.user_id, x.track_id });
                table.ForeignKey(
                    name: "FK_track_play_marks_tracks_track_id",
                    column: x => x.track_id,
                    principalTable: "tracks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_track_play_marks_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_track_play_marks_track_id",
            table: "track_play_marks",
            column: "track_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "track_play_marks");
    }
}
