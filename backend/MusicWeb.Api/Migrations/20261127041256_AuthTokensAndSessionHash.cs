using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261127041256_AuthTokensAndSessionHash : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "token_hash",
            table: "sessions",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateTable(
            name: "auth_tokens",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                purpose = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                used_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_auth_tokens", x => x.id);
                table.ForeignKey(
                    name: "FK_auth_tokens_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_sessions_token_hash",
            table: "sessions",
            column: "token_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_auth_tokens_token_hash",
            table: "auth_tokens",
            column: "token_hash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_auth_tokens_user_id_purpose",
            table: "auth_tokens",
            columns: new[] { "user_id", "purpose" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "auth_tokens");

        migrationBuilder.DropIndex(
            name: "IX_sessions_token_hash",
            table: "sessions");

        migrationBuilder.DropColumn(
            name: "token_hash",
            table: "sessions");
    }
}
