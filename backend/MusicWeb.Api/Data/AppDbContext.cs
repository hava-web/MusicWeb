using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<AuthToken> AuthTokens => Set<AuthToken>();
    public DbSet<Artist> Artists => Set<Artist>();
    public DbSet<Album> Albums => Set<Album>();
    public DbSet<Track> Tracks => Set<Track>();
    public DbSet<TrackArtist> TrackArtists => Set<TrackArtist>();
    public DbSet<Genre> Genres => Set<Genre>();
    public DbSet<TrackGenre> TrackGenres => Set<TrackGenre>();
    public DbSet<Playlist> Playlists => Set<Playlist>();
    public DbSet<PlaylistTrack> PlaylistTracks => Set<PlaylistTrack>();
    public DbSet<LikedTrack> LikedTracks => Set<LikedTrack>();
    public DbSet<SavedAlbum> SavedAlbums => Set<SavedAlbum>();
    public DbSet<FollowedArtist> FollowedArtists => Set<FollowedArtist>();
    public DbSet<Shelf> Shelves => Set<Shelf>();
    public DbSet<ShelfItem> ShelfItems => Set<ShelfItem>();
    public DbSet<TrackPlayMark> TrackPlayMarks => Set<TrackPlayMark>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.Property(x => x.Email).HasMaxLength(320).IsRequired();
            e.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ProviderSubject).HasMaxLength(255).IsRequired();
            e.Property(x => x.AuthProvider).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(x => new { x.AuthProvider, x.ProviderSubject }).IsUnique();
            // The unique lower(email) index for Password accounts is an expression index, which EF
            // cannot model; it is created with raw SQL in the InitialCreate migration.
        });

        b.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
        });

        b.Entity<AuthToken>(e =>
        {
            e.ToTable("auth_tokens");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Purpose).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.TokenHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => new { x.UserId, x.Purpose });
        });

        b.Entity<Artist>().ToTable("artists");
        b.Entity<Album>(e =>
        {
            e.ToTable("albums");
            e.HasOne(x => x.Artist).WithMany().HasForeignKey(x => x.ArtistId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Track>(e =>
        {
            e.ToTable("tracks");
            e.HasOne(x => x.Album).WithMany().HasForeignKey(x => x.AlbumId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Artist).WithMany().HasForeignKey(x => x.ArtistId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AlbumId);
        });
        b.Entity<TrackArtist>(e =>
        {
            e.ToTable("track_artists");
            e.HasKey(x => new { x.TrackId, x.ArtistId });
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Artist).WithMany().HasForeignKey(x => x.ArtistId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.ArtistId);
        });
        b.Entity<Genre>(e => { e.ToTable("genres"); e.HasIndex(x => x.Name).IsUnique(); });
        b.Entity<TrackGenre>(e =>
        {
            e.ToTable("track_genres");
            e.HasKey(x => new { x.TrackId, x.GenreId });
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Genre).WithMany().HasForeignKey(x => x.GenreId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Playlist>(e =>
        {
            e.ToTable("playlists");
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.UserId);
        });
        b.Entity<PlaylistTrack>(e =>
        {
            e.ToTable("playlist_tracks");
            e.HasKey(x => new { x.PlaylistId, x.TrackId });
            e.HasOne(x => x.Playlist).WithMany().HasForeignKey(x => x.PlaylistId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PlaylistId, x.Position });
        });
        b.Entity<LikedTrack>(e =>
        {
            e.ToTable("liked_tracks");
            e.HasKey(x => new { x.UserId, x.TrackId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<SavedAlbum>(e =>
        {
            e.ToTable("saved_albums");
            e.HasKey(x => new { x.UserId, x.AlbumId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Album).WithMany().HasForeignKey(x => x.AlbumId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FollowedArtist>(e =>
        {
            e.ToTable("followed_artists");
            e.HasKey(x => new { x.UserId, x.ArtistId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Artist).WithMany().HasForeignKey(x => x.ArtistId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Shelf>().ToTable("shelves");
        b.Entity<ShelfItem>(e =>
        {
            e.ToTable("shelf_items");
            e.Property(x => x.ItemType).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Shelf).WithMany().HasForeignKey(x => x.ShelfId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.ShelfId, x.Position });
        });

        b.Entity<TrackPlayMark>(e =>
        {
            e.ToTable("track_play_marks");
            e.HasKey(x => new { x.UserId, x.TrackId });
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.TrackId);
        });

        // snake_case columns, keys and indexes
        foreach (var entity in b.Model.GetEntityTypes())
        {
            foreach (var p in entity.GetProperties())
                p.SetColumnName(Snake(p.Name));
        }
    }

    private static string Snake(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
