using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;
using Testcontainers.PostgreSql;

namespace MusicWeb.Api.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);
}

public class SchemaTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    private static User NewUser(AuthProvider provider, string subject, string email) => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        DisplayName = "Test",
        AuthProvider = provider,
        ProviderSubject = subject,
        Role = UserRole.Listener,
        CreatedAt = DateTime.UtcNow,
    };

    [Fact]
    public async Task Migrations_apply_and_create_expected_tables()
    {
        await using var db = fixture.CreateContext();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var tables = await db.Database
            .SqlQueryRaw<string>("select table_name as \"Value\" from information_schema.tables where table_schema='public'")
            .ToListAsync();
        foreach (var t in new[] { "users", "sessions", "artists", "albums", "tracks", "track_artists", "genres",
                     "track_genres", "playlists", "playlist_tracks", "liked_tracks", "saved_albums",
                     "followed_artists", "shelves", "shelf_items" })
            Assert.Contains(t, tables);
        Assert.DoesNotContain("external_logins", tables);
    }

    [Fact]
    public async Task Duplicate_provider_and_subject_throws()
    {
        var subject = Guid.NewGuid().ToString();
        await using var db = fixture.CreateContext();
        db.Users.Add(NewUser(AuthProvider.Google, subject, "a@example.com"));
        await db.SaveChangesAsync();

        await using var db2 = fixture.CreateContext();
        db2.Users.Add(NewUser(AuthProvider.Google, subject, "b@example.com"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task Same_email_with_different_provider_is_allowed()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        await using var db = fixture.CreateContext();
        db.Users.Add(NewUser(AuthProvider.Password, email, email));
        db.Users.Add(NewUser(AuthProvider.Google, Guid.NewGuid().ToString(), email));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Password_emails_are_unique_case_insensitively()
    {
        var local = Guid.NewGuid().ToString("N");
        await using var db = fixture.CreateContext();
        db.Users.Add(NewUser(AuthProvider.Password, "s1" + local, $"{local}@Example.com"));
        await db.SaveChangesAsync();

        await using var db2 = fixture.CreateContext();
        db2.Users.Add(NewUser(AuthProvider.Password, "s2" + local, $"{local}@example.COM"));
        await Assert.ThrowsAsync<DbUpdateException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task Required_indexes_exist()
    {
        await using var db = fixture.CreateContext();
        var defs = await db.Database
            .SqlQueryRaw<string>("select indexdef as \"Value\" from pg_indexes where schemaname='public'")
            .ToListAsync();
        Assert.Contains(defs, d => d.Contains("ON public.tracks") && d.Contains("(album_id)"));
        Assert.Contains(defs, d => d.Contains("ON public.track_artists") && d.Contains("(artist_id)"));
        Assert.Contains(defs, d => d.Contains("ON public.playlist_tracks") && d.Contains("(playlist_id, \"position\")") || d.Contains("ON public.playlist_tracks") && d.Contains("(playlist_id, position)"));
    }
}
