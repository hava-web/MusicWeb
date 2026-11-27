using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MusicWeb.Api.Migrations;

/// <inheritdoc />
public partial class _20261127040628_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "artists",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                bio = table.Column<string>(type: "text", nullable: true),
                image_key = table.Column<string>(type: "text", nullable: true),
                is_hidden = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_artists", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "genres",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_genres", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "shelves",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "text", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shelves", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "users",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                display_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                auth_provider = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                provider_subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                password_hash = table.Column<string>(type: "text", nullable: true),
                email_verified_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_users", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "albums",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "text", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false),
                release_year = table.Column<int>(type: "integer", nullable: true),
                cover_key = table.Column<string>(type: "text", nullable: true),
                is_hidden = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_albums", x => x.id);
                table.ForeignKey(
                    name: "FK_albums_artists_artist_id",
                    column: x => x.artist_id,
                    principalTable: "artists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "shelf_items",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shelf_id = table.Column<Guid>(type: "uuid", nullable: false),
                item_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                item_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_shelf_items", x => x.id);
                table.ForeignKey(
                    name: "FK_shelf_items_shelves_shelf_id",
                    column: x => x.shelf_id,
                    principalTable: "shelves",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "followed_artists",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false),
                followed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_followed_artists", x => new { x.user_id, x.artist_id });
                table.ForeignKey(
                    name: "FK_followed_artists_artists_artist_id",
                    column: x => x.artist_id,
                    principalTable: "artists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_followed_artists_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "playlists",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_playlists", x => x.id);
                table.ForeignKey(
                    name: "FK_playlists_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "sessions",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                revoked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_sessions", x => x.id);
                table.ForeignKey(
                    name: "FK_sessions_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "saved_albums",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                album_id = table.Column<Guid>(type: "uuid", nullable: false),
                saved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_saved_albums", x => new { x.user_id, x.album_id });
                table.ForeignKey(
                    name: "FK_saved_albums_albums_album_id",
                    column: x => x.album_id,
                    principalTable: "albums",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_saved_albums_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "tracks",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                title = table.Column<string>(type: "text", nullable: false),
                album_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false),
                duration_ms = table.Column<int>(type: "integer", nullable: false),
                full_file_key = table.Column<string>(type: "text", nullable: false),
                preview_file_key = table.Column<string>(type: "text", nullable: false),
                plays_count = table.Column<long>(type: "bigint", nullable: false),
                is_hidden = table.Column<bool>(type: "boolean", nullable: false),
                deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_tracks", x => x.id);
                table.ForeignKey(
                    name: "FK_tracks_albums_album_id",
                    column: x => x.album_id,
                    principalTable: "albums",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_tracks_artists_artist_id",
                    column: x => x.artist_id,
                    principalTable: "artists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "liked_tracks",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                track_id = table.Column<Guid>(type: "uuid", nullable: false),
                liked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_liked_tracks", x => new { x.user_id, x.track_id });
                table.ForeignKey(
                    name: "FK_liked_tracks_tracks_track_id",
                    column: x => x.track_id,
                    principalTable: "tracks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_liked_tracks_users_user_id",
                    column: x => x.user_id,
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "playlist_tracks",
            columns: table => new
            {
                playlist_id = table.Column<Guid>(type: "uuid", nullable: false),
                track_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                added_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_playlist_tracks", x => new { x.playlist_id, x.track_id });
                table.ForeignKey(
                    name: "FK_playlist_tracks_playlists_playlist_id",
                    column: x => x.playlist_id,
                    principalTable: "playlists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_playlist_tracks_tracks_track_id",
                    column: x => x.track_id,
                    principalTable: "tracks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "track_artists",
            columns: table => new
            {
                track_id = table.Column<Guid>(type: "uuid", nullable: false),
                artist_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_track_artists", x => new { x.track_id, x.artist_id });
                table.ForeignKey(
                    name: "FK_track_artists_artists_artist_id",
                    column: x => x.artist_id,
                    principalTable: "artists",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_track_artists_tracks_track_id",
                    column: x => x.track_id,
                    principalTable: "tracks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "track_genres",
            columns: table => new
            {
                track_id = table.Column<Guid>(type: "uuid", nullable: false),
                genre_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_track_genres", x => new { x.track_id, x.genre_id });
                table.ForeignKey(
                    name: "FK_track_genres_genres_genre_id",
                    column: x => x.genre_id,
                    principalTable: "genres",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_track_genres_tracks_track_id",
                    column: x => x.track_id,
                    principalTable: "tracks",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_albums_artist_id",
            table: "albums",
            column: "artist_id");

        migrationBuilder.CreateIndex(
            name: "IX_followed_artists_artist_id",
            table: "followed_artists",
            column: "artist_id");

        migrationBuilder.CreateIndex(
            name: "IX_genres_name",
            table: "genres",
            column: "name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_liked_tracks_track_id",
            table: "liked_tracks",
            column: "track_id");

        migrationBuilder.CreateIndex(
            name: "IX_playlist_tracks_playlist_id_position",
            table: "playlist_tracks",
            columns: new[] { "playlist_id", "position" });

        migrationBuilder.CreateIndex(
            name: "IX_playlist_tracks_track_id",
            table: "playlist_tracks",
            column: "track_id");

        migrationBuilder.CreateIndex(
            name: "IX_playlists_user_id",
            table: "playlists",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_saved_albums_album_id",
            table: "saved_albums",
            column: "album_id");

        migrationBuilder.CreateIndex(
            name: "IX_sessions_user_id",
            table: "sessions",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "IX_shelf_items_shelf_id_position",
            table: "shelf_items",
            columns: new[] { "shelf_id", "position" });

        migrationBuilder.CreateIndex(
            name: "IX_track_artists_artist_id",
            table: "track_artists",
            column: "artist_id");

        migrationBuilder.CreateIndex(
            name: "IX_track_genres_genre_id",
            table: "track_genres",
            column: "genre_id");

        migrationBuilder.CreateIndex(
            name: "IX_tracks_album_id",
            table: "tracks",
            column: "album_id");

        migrationBuilder.CreateIndex(
            name: "IX_tracks_artist_id",
            table: "tracks",
            column: "artist_id");

        migrationBuilder.CreateIndex(
            name: "IX_users_auth_provider_provider_subject",
            table: "users",
            columns: new[] { "auth_provider", "provider_subject" },
            unique: true);

        migrationBuilder.Sql(
            "CREATE UNIQUE INDEX ix_users_password_email_lower ON users (lower(email)) WHERE auth_provider = 'Password';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "followed_artists");

        migrationBuilder.DropTable(
            name: "liked_tracks");

        migrationBuilder.DropTable(
            name: "playlist_tracks");

        migrationBuilder.DropTable(
            name: "saved_albums");

        migrationBuilder.DropTable(
            name: "sessions");

        migrationBuilder.DropTable(
            name: "shelf_items");

        migrationBuilder.DropTable(
            name: "track_artists");

        migrationBuilder.DropTable(
            name: "track_genres");

        migrationBuilder.DropTable(
            name: "playlists");

        migrationBuilder.DropTable(
            name: "shelves");

        migrationBuilder.DropTable(
            name: "genres");

        migrationBuilder.DropTable(
            name: "tracks");

        migrationBuilder.DropTable(
            name: "users");

        migrationBuilder.DropTable(
            name: "albums");

        migrationBuilder.DropTable(
            name: "artists");
    }
}
