using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicWeb.Api.Data;
using MusicWeb.Api.Email;
using Testcontainers.PostgreSql;

namespace MusicWeb.Api.Tests;

/// <summary>Records every email so tests can read the links that would be sent.</summary>
public sealed class CapturingEmailSender : IEmailSender
{
    public ConcurrentQueue<(string To, string Subject, string Body)> Sent { get; } = new();

    public Task SendAsync(string to, string subject, string body)
    {
        Sent.Enqueue((to, subject, body));
        return Task.CompletedTask;
    }
}

/// <summary>A clock tests can move forward.</summary>
public sealed class MutableTimeProvider : TimeProvider
{
    private long _offsetTicks;
    public void Advance(TimeSpan by) => Interlocked.Add(ref _offsetTicks, by.Ticks);
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddTicks(Interlocked.Read(ref _offsetTicks));
}

public class AuthApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public CapturingEmailSender Emails { get; } = new();
    public MutableTimeProvider Clock { get; } = new();

    public async Task InitializeAsync()
    {
        await _db.StartAsync();
        await using var ctx = CreateDbContext();
        await ctx.Database.MigrateAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    public AppDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_db.GetConnectionString()).Options);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        // The IP limiter is shared by every test (TestServer has no remote IP); keep it out of the way.
        // The per-email login limit keeps its production default.
        builder.UseSetting("Auth:RateLimit:LoginPerIpPermitLimit", "1000");
        builder.UseSetting("Auth:RateLimit:AuthPerIpPermitLimit", "1000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public HttpClient NewClient(bool handleCookies = true) => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = handleCookies,
        AllowAutoRedirect = false,
    });
}

public class PasswordAuthTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private const string Password = "correct horse battery";
    private const string GenericLoginError = "Email hoặc mật khẩu không đúng.";

    private static string UniqueEmail(string prefix = "user") => $"{prefix}-{Guid.NewGuid():N}@mail.com";

    private string LastTokenFor(string email, string path)
    {
        var mail = factory.Emails.Sent.Last(m => m.To == email.ToLowerInvariant() && m.Body.Contains(path));
        var match = Regex.Match(mail.Body, Regex.Escape(path) + @"\?token=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, $"no {path} link in: {mail.Body}");
        return match.Groups[1].Value;
    }

    private static Task<HttpResponseMessage> Register(HttpClient c, string email, string password, string name = "Tester") =>
        c.PostAsJsonAsync("/api/auth/register", new { email, password, displayName = name });

    private static Task<HttpResponseMessage> Login(HttpClient c, string email, string password) =>
        c.PostAsJsonAsync("/api/auth/login", new { email, password });

    /// <summary>
    /// POSTs JSON with a fresh X-XSRF-TOKEN. With <paramref name="manualCookie"/> null the client's
    /// cookie container carries the anti-forgery cookie; otherwise (a client with cookies off) the
    /// given cookie string plus the anti-forgery cookie are sent by hand.
    /// </summary>
    private static async Task<HttpResponseMessage> Post(HttpClient c, string url, object body, string? manualCookie = null)
    {
        var csrf = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        if (!string.IsNullOrEmpty(manualCookie)) csrf.Headers.Add("Cookie", manualCookie);
        var csrfRes = await c.SendAsync(csrf);
        Assert.Equal(HttpStatusCode.OK, csrfRes.StatusCode);
        var token = (await csrfRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;

        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("X-XSRF-TOKEN", token);
        if (manualCookie is not null)
        {
            var xsrf = csrfRes.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_xsrf=")).Split(';')[0];
            req.Headers.Add("Cookie", string.IsNullOrEmpty(manualCookie) ? xsrf : $"{manualCookie}; {xsrf}");
        }
        return await c.SendAsync(req);
    }

    private async Task RegisterAndVerify(HttpClient c, string email, string password = Password, string? manualCookie = null)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, email, password)).StatusCode);
        var token = LastTokenFor(email, "/verify-email");
        var verify = await Post(c, "/api/auth/verify-email", new { token }, manualCookie);
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
    }

    private static string Sha256Hex(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    [Fact]
    public async Task Register_SameEmailTwice_Returns202AndCreatesOneAccount()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();

        var first = await Register(c, email, Password);
        var second = await Register(c, email.ToUpperInvariant(), "another password", "Someone else");

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());

        await using var db = factory.CreateDbContext();
        var users = await db.Users.Where(u => u.Email.ToLower() == email.ToLowerInvariant()).ToListAsync();
        var user = Assert.Single(users);
        Assert.Equal(email.ToLowerInvariant(), user.Email);
        Assert.Equal("Tester", user.DisplayName);
        // No usable password until a link is clicked; each attempt's bcrypt hash waits on its own token.
        Assert.Null(user.PasswordHash);
        var pending = await db.AuthTokens.Where(t => t.UserId == user.Id).Select(t => t.PendingPasswordHash).ToListAsync();
        Assert.Equal(2, pending.Count);
        Assert.All(pending, h => Assert.StartsWith("$2", h));
    }

    [Fact]
    public async Task Register_PreRegisteredByAttacker_VictimLinkActivatesVictimPassword()
    {
        var c = factory.NewClient();
        var email = UniqueEmail("victim");
        const string attackerPassword = "attacker password 1";
        const string victimPassword = "victim password 2";

        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, email, attackerPassword, "Attacker")).StatusCode);
        var attackerLink = LastTokenFor(email, "/verify-email");
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, email, victimPassword, "Victim")).StatusCode);
        var victimLink = LastTokenFor(email, "/verify-email");
        Assert.NotEqual(attackerLink, victimLink);

        var verify = await Post(c, "/api/auth/verify-email", new { token = victimLink });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email, attackerPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, victimPassword)).StatusCode);

        // The attacker's link (sitting in the victim's inbox) can no longer change the password.
        var late = await Post(c, "/api/auth/verify-email", new { token = attackerLink });
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email, attackerPassword)).StatusCode);
    }

    [Fact]
    public async Task Register_SecondAttempt_DoesNotChangeExistingAccount()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        await Register(c, email, Password);
        await using var db = factory.CreateDbContext();
        var before = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);

        await Register(c, email, "attacker password 1", "Attacker");

        var after = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.Equal(before.DisplayName, after.DisplayName);
        Assert.Equal(before.EmailVerifiedAt, after.EmailVerifiedAt);

        // Verified account: still 202, hash unchanged, and the notice carries no usable link.
        await RegisterAndVerifyExisting(c, email);
        var verified = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        var sentBefore = factory.Emails.Sent.Count;
        var again = await Register(c, email, "attacker password 2", "Attacker");
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        var final = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        Assert.Equal(verified.PasswordHash, final.PasswordHash);
        Assert.Equal(sentBefore + 1, factory.Emails.Sent.Count);
        Assert.DoesNotContain("token=", factory.Emails.Sent.Last().Body);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email, "attacker password 2")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, Password)).StatusCode);
    }

    private async Task RegisterAndVerifyExisting(HttpClient c, string email)
    {
        // Use the first (owner's) link, i.e. the one carrying Password.
        var first = factory.Emails.Sent.First(m => m.To == email && m.Body.Contains("/verify-email"));
        var token = Regex.Match(first.Body, @"/verify-email\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
        var verify = await Post(c, "/api/auth/verify-email", new { token });
        Assert.Equal(HttpStatusCode.NoContent, verify.StatusCode);
    }

    [Fact]
    public async Task Register_WithShortPassword_Returns400()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();

        var response = await Register(c, email, "1234567");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = factory.CreateDbContext();
        Assert.False(await db.Users.AnyAsync(u => u.Email == email));
    }

    [Fact]
    public async Task Login_BeforeEmailVerified_Returns401()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        Assert.Equal(HttpStatusCode.Accepted, (await Register(c, email, Password)).StatusCode);

        var response = await Login(c, email, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(GenericLoginError, body.GetProperty("message").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Login_EmailCaseInsensitive_MatchesSameAccount()
    {
        var c = factory.NewClient();
        var local = Guid.NewGuid().ToString("N");
        await RegisterAndVerify(c, $"User{local}@Mail.com");

        var response = await Login(c, $"user{local}@mail.com", Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var me = await c.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal($"user{local}@mail.com", me.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Login_WrongPassword_ReturnsSameGenericMessageAsUnknownEmail()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        await RegisterAndVerify(c, email);

        var wrong = await Login(c, email, "not the password");
        var unknown = await Login(c, UniqueEmail("nobody"), "not the password");

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        var wrongBody = await wrong.Content.ReadAsStringAsync();
        Assert.Equal(wrongBody, await unknown.Content.ReadAsStringAsync());
        Assert.Equal(GenericLoginError, JsonDocument.Parse(wrongBody).RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Session_CookieIsHttpOnlyAndSameSiteLax()
    {
        var c = factory.NewClient(handleCookies: false);
        var email = UniqueEmail();
        await RegisterAndVerify(c, email, manualCookie: "");

        var response = await Login(c, email, Password);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), h => h.StartsWith("mw_session="));
        var parts = cookie.Split(';', StringSplitOptions.TrimEntries);
        Assert.Contains(parts, p => p.Equals("httponly", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("secure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("samesite=lax", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parts, p => p.Equals("path=/", StringComparison.OrdinalIgnoreCase));
        var expires = DateTimeOffset.Parse(parts.Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);
        var lifetime = expires - factory.Clock.GetUtcNow();
        Assert.InRange(lifetime.TotalDays, 13.9, 14.01);

        // Only a hash of the token is stored server side.
        var raw = parts[0]["mw_session=".Length..];
        await using var db = factory.CreateDbContext();
        var hashes = await db.Database.SqlQueryRaw<string>("select token_hash as \"Value\" from sessions").ToListAsync();
        Assert.DoesNotContain(raw, hashes);
        Assert.Contains(Sha256Hex(raw), hashes);
    }

    [Fact]
    public async Task Logout_RevokesSession_MeReturns401()
    {
        var c = factory.NewClient(handleCookies: false);
        var email = UniqueEmail();
        await RegisterAndVerify(c, email, manualCookie: "");
        var login = await Login(c, email, Password);
        var cookie = login.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_session=")).Split(';')[0];

        HttpRequestMessage WithCookie(HttpMethod m, string url)
        {
            var req = new HttpRequestMessage(m, url);
            req.Headers.Add("Cookie", cookie);
            return req;
        }

        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(WithCookie(HttpMethod.Get, "/api/auth/me"))).StatusCode);

        // Without the anti-forgery header the logout is refused and the session survives.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(WithCookie(HttpMethod.Post, "/api/auth/logout"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(WithCookie(HttpMethod.Get, "/api/auth/me"))).StatusCode);

        var logout = await Post(c, "/api/auth/logout", new { }, cookie);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var cleared = logout.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_session="));
        Assert.Contains("expires=Thu, 01 Jan 1970", cleared, StringComparison.OrdinalIgnoreCase);

        // Re-sending the old cookie must fail: the session is revoked on the server, not just forgotten by the browser.
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(WithCookie(HttpMethod.Get, "/api/auth/me"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task ResetToken_ExpiresAfter60Minutes_And_IsSingleUse()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        await RegisterAndVerify(c, email);

        // Unknown email: same 202, nothing sent.
        var sentBefore = factory.Emails.Sent.Count;
        var unknown = await Post(c, "/api/auth/forgot-password", new { email = UniqueEmail("nobody") });
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(sentBefore, factory.Emails.Sent.Count);

        // Token older than 60 minutes is rejected.
        var forgot = await Post(c, "/api/auth/forgot-password", new { email = email.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.Accepted, forgot.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await forgot.Content.ReadAsStringAsync());
        var expired = LastTokenFor(email, "/reset-password");
        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        var late = await Post(c, "/api/auth/reset-password", new { token = expired, newPassword = "brand new password" });
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);

        // A fresh token still works at 59 minutes, once.
        await Post(c, "/api/auth/forgot-password", new { email });
        var token = LastTokenFor(email, "/reset-password");
        Assert.NotEqual(expired, token);
        await using (var db = factory.CreateDbContext())
        {
            var stored = await db.Database.SqlQueryRaw<string>("select token_hash as \"Value\" from auth_tokens").ToListAsync();
            Assert.DoesNotContain(token, stored);
            Assert.Contains(Sha256Hex(token), stored);
        }
        factory.Clock.Advance(TimeSpan.FromMinutes(59));
        var ok = await Post(c, "/api/auth/reset-password", new { token, newPassword = "brand new password" });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var again = await Post(c, "/api/auth/reset-password", new { token, newPassword = "another new password" });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email, Password)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, "brand new password")).StatusCode);
    }

    [Fact]
    public async Task ResetPassword_RevokesExistingSessions()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        await RegisterAndVerify(c, email);
        Assert.Equal(HttpStatusCode.NoContent, (await Login(c, email, Password)).StatusCode);

        await Post(c, "/api/auth/forgot-password", new { email });
        var token = LastTokenFor(email, "/reset-password");
        var reset = await Post(c, "/api/auth/reset-password", new { token, newPassword = "brand new password" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Login_RepeatedAttemptsForOneEmail_Returns429()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        await RegisterAndVerify(c, email);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(c, email, "wrong password " + i)).StatusCode);

        // Case variants share the same limit; even the right password is refused while limited.
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Login(c, email.ToUpperInvariant(), Password)).StatusCode);
    }
}
