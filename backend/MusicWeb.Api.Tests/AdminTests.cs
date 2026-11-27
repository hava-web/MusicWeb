using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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
    public async Task Seeder_ExistingListener_IsPromotedAndVerified_KeepingPassword()
    {
        var email = $"promo-{Guid.NewGuid():N}@mail.com";
        var hash = Hasher.Hash("listener password 1");
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = email, ProviderSubject = email, DisplayName = "L",
                AuthProvider = AuthProvider.Password, PasswordHash = hash, Role = UserRole.Listener, CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        await using var db2 = factory.CreateDbContext();
        await SeedAsync(db2, Config(email, "env password 12345"));

        await using var check = factory.CreateDbContext();
        var u = await check.Users.SingleAsync(x => x.Email == email);
        Assert.Equal(UserRole.Admin, u.Role);
        Assert.NotNull(u.EmailVerifiedAt);
        Assert.Equal(hash, u.PasswordHash);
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
}
