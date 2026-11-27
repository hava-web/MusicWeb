using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261127041819_VerificationPendingPasswordHash : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "pending_password_hash",
            table: "auth_tokens",
            type: "text",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "pending_password_hash",
            table: "auth_tokens");
    }
}
