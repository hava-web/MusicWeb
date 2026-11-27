using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using MusicWeb.Api.Admin;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Tests;

/// <summary>Host with ADMIN_EMAIL / ADMIN_PASSWORD set, so the startup seed creates the admin.</summary>
public sealed class AdminApiFactory : AuthApiFactory
{
    public const string AdminEmail = "Boss@Example.com";
    public const string AdminPassword = "seeded admin password";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ADMIN_EMAIL", "  " + AdminEmail + " ");
        builder.UseSetting("ADMIN_PASSWORD", AdminPassword);
    }
}

public class AdminTests(AdminApiFactory factory) : IClassFixture<AdminApiFactory>
{
    private const string AdminPath = "/api/admin/ping";
    private static readonly PasswordHashing Hasher = new();

    private static IConfiguration Config(string? email, string? password) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ADMIN_EMAIL"] = email,
            ["ADMIN_PASSWORD"] = password,
        }).Build();

    private static Task SeedAsync(AppDbContext db, IConfiguration config, bool development = true) =>
        AdminSeeder.EnsureAdminAsync(db, config, Hasher, TimeProvider.System, NullLogger.Instance, development);

    private static async Task<HttpResponseMessage> Login(HttpClient c, string email, string password)
    {
        var csrfRes = await c.GetAsync("/api/auth/csrf");
        var token = (await csrfRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { email, password }) };
        req.Headers.Add("X-XSRF-TOKEN", token);
        return await c.SendAsync(req);
    }

    [Fact]
    public async Task Seeder_CreatesVerifiedAdmin_Once()
    {
        var email = $"seed-{Guid.NewGuid():N}@mail.com";
        const string password = "seed password 123";
        await using var db = factory.CreateDbContext();

        await SeedAsync(db, Config("  " + email.ToUpperInvariant() + " ", password));
        await SeedAsync(db, Config(email, password));

        await using var check = factory.CreateDbContext();
        var admin = await check.Users.SingleAsync(u => u.Email == email);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.Equal(AuthProvider.Password, admin.AuthProvider);
        Assert.NotNull(admin.EmailVerifiedAt);
        Assert.StartsWith("$2", admin.PasswordHash);
        Assert.DoesNotContain(password, admin.PasswordHash);
        Assert.True(Hasher.Verify(password, admin.PasswordHash));
    }

    [Fact]
    public async Task Seeder_SecondRun_ChangesNothing()
    {
        var email = $"idem-{Guid.NewGuid():N}@mail.com";
        await using var db = factory.CreateDbContext();
        await SeedAsync(db, Config(email, "first password 1"));
        await using var db2 = factory.CreateDbContext();
        var before = await db2.Users.AsNoTracking().SingleAsync(u => u.Email == email);

        await SeedAsync(db2, Config(email, "different password 2"));

        await using var db3 = factory.CreateDbContext();
        var after = await db3.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.EmailVerifiedAt, after.EmailVerifiedAt);
        Assert.Equal(before.Id, after.Id);
    }

    [Fact]
    public async Task Seeder_MissingConfig_InDevelopment_DoesNothing()
    {
        await using var db = factory.CreateDbContext();
        var before = await db.Users.CountAsync();

        await SeedAsync(db, Config(null, null));
        await SeedAsync(db, Config("x@mail.com", ""));
        await SeedAsync(db, Config("", "some password 123"));

        Assert.Equal(before, await db.Users.CountAsync());
    }

    [Fact]
    public async Task Seeder_MissingConfig_OutsideDevelopment_Throws()
    {
        await using var db = factory.CreateDbContext();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db, Config(null, "pw"), development: false));
        Assert.Contains("ADMIN_EMAIL", ex.Message);
        ex = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db, Config("a@mail.com", null), development: false));
        Assert.Contains("ADMIN_PASSWORD", ex.Message);
    }

    [Fact]
    public async Task Seeder_RejectsInvalidEmailOrShortPassword()
    {
        await using var db = factory.CreateDbContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db, Config("not-an-email", "long enough pw")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(db, Config("ok@mail.com", "short")));
    }

    [Fact]
    public async Task SeededAdmin_CanLogInWithPassword()
    {
        // The host seeded this account at startup from ADMIN_EMAIL / ADMIN_PASSWORD.
        var c = factory.NewClient();
        var res = await Login(c, AdminApiFactory.AdminEmail.ToLowerInvariant(), AdminApiFactory.AdminPassword);
        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_Anonymous_Returns401()
    {
        var c = factory.NewClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync(AdminPath)).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_AsListener_Returns403()
    {
        var email = $"listener-{Guid.NewGuid():N}@mail.com";
        const string password = "listener password 1";
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "L",
                AuthProvider = AuthProvider.Password, PasswordHash = Hasher.Hash(password), EmailVerifiedAt = DateTime.UtcNow,
                Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var c = factory.NewClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, password)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync(AdminPath)).StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_AsAdmin_Returns200()
    {
        var c = factory.NewClient();
        Assert.Equal(HttpStatusCode.NoContent,
            (await Login(c, AdminApiFactory.AdminEmail.ToLowerInvariant(), AdminApiFactory.AdminPassword)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(AdminPath)).StatusCode);
    }

    private async Task<Guid> InsertPasswordUser(string email, string hash, DateTime? verifiedAt)
    {
        await using var db = factory.CreateDbContext();
        var u = new User
        {
            Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "X",
            AuthProvider = AuthProvider.Password, PasswordHash = hash, EmailVerifiedAt = verifiedAt,
            Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    [Fact]
    public async Task Seeder_UnverifiedExistingAccount_GetsAdminPassword_AndTokensRevoked()
    {
        var email = $"unverified-{Guid.NewGuid():N}@mail.com";
        const string adminPassword = "operator password 9";
        var id = await InsertPasswordUser(email, Hasher.Hash("squatter password 1"), null);
        await using (var db = factory.CreateDbContext())
        {
            db.AuthTokens.Add(new AuthToken
            {
                Id = Guid.NewGuid(), UserId = id, Purpose = AuthTokenPurpose.EmailVerification,
                TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddHours(1),
                PendingPasswordHash = Hasher.Hash("squatter password 1"),
            });
            await db.SaveChangesAsync();
        }

        await using (var db = factory.CreateDbContext())
            await SeedAsync(db, Config(email, adminPassword));

        await using var check = factory.CreateDbContext();
        var u = await check.Users.SingleAsync(x => x.Id == id);
        Assert.Equal(UserRole.Admin, u.Role);
        Assert.NotNull(u.EmailVerifiedAt);
        Assert.True(Hasher.Verify(adminPassword, u.PasswordHash));
        Assert.False(Hasher.Verify("squatter password 1", u.PasswordHash));
        Assert.All(await check.AuthTokens.Where(t => t.UserId == id).ToListAsync(), t => Assert.NotNull(t.UsedAt));

        var c = factory.NewClient();
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, adminPassword)).StatusCode);
    }

    [Fact]
    public async Task Seeder_VerifiedExistingAccount_KeepsHash()
    {
        var email = $"verified-{Guid.NewGuid():N}@mail.com";
        var hash = Hasher.Hash("owner password 1");
        var id = await InsertPasswordUser(email, hash, DateTime.UtcNow.AddDays(-1));

        await using (var db = factory.CreateDbContext())
            await SeedAsync(db, Config(email, "operator password 9"));

        await using var check = factory.CreateDbContext();
        var u = await check.Users.SingleAsync(x => x.Id == id);
        Assert.Equal(hash, u.PasswordHash);
        Assert.Equal(UserRole.Admin, u.Role);
    }

    [Fact]
    public async Task Startup_AgainstEmptyDatabase_MigratesThenSeeds()
    {
        await using var pg = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await pg.StartAsync();
        await using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", pg.GetConnectionString());
            b.UseSetting("ADMIN_EMAIL", "fresh@mail.com");
            b.UseSetting("ADMIN_PASSWORD", "fresh admin password");
        });
        host.CreateClient(); // starts the host: migrate, then seed

        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(pg.GetConnectionString()).Options);
        var admin = await db.Users.SingleAsync(u => u.Email == "fresh@mail.com");
        Assert.Equal(UserRole.Admin, admin.Role);
    }
}
