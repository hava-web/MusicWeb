using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MusicWeb.Api.Auth;

namespace MusicWeb.Api.Tests;

/// <summary>
/// Adds a terminal probe after the app's pipeline, standing in for the /api/me and /api/admin
/// endpoints later tasks add. Requests reach it only if every middleware in the app let them through.
/// Matching ignores case, as endpoint routing does.
/// </summary>
public sealed class CsrfApiFactory : AuthApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s => s.AddTransient<IStartupFilter, ProbeStartupFilter>());
    }

    private sealed class ProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(async ctx =>
            {
                var path = ctx.Request.Path;
                if (!path.Equals("/api/me/probe", StringComparison.OrdinalIgnoreCase)
                    && !path.Equals("/api/admin/probe", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                var current = ctx.RequestServices.GetRequiredService<CurrentUser>();
                await ctx.Response.WriteAsJsonAsync(new { authenticated = current.IsAuthenticated, userId = current.User?.Id });
            });
        };
    }
}

public class CsrfTests(CsrfApiFactory factory) : IClassFixture<CsrfApiFactory>
{
    private const string Password = "correct horse battery";
    private const string Header = "X-XSRF-TOKEN";

    private static string UniqueEmail() => $"csrf-{Guid.NewGuid():N}@mail.com";

    private async Task<HttpClient> LoggedInClient() => (await LoginFlow()).Client;

    /// <summary>Registers, verifies and logs in; also returns the token fetched before login.</summary>
    private async Task<(HttpClient Client, string PreLoginToken)> LoginFlow()
    {
        var c = factory.NewClient();
        var email = UniqueEmail();
        Assert.Equal(HttpStatusCode.Accepted,
            (await c.PostAsJsonAsync("/api/auth/register", new { email, password = Password, displayName = "T" })).StatusCode);
        var mail = factory.Emails.Sent.Last(m => m.To == email && m.Body.Contains("/verify-email"));
        var token = Regex.Match(mail.Body, @"/verify-email\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
        var verify = new HttpRequestMessage(HttpMethod.Post, "/api/auth/verify-email") { Content = JsonContent.Create(new { token }) };
        var pre = await CsrfToken(c);
        verify.Headers.Add(Header, pre);
        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(verify)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await c.PostAsJsonAsync("/api/auth/login", new { email, password = Password })).StatusCode);
        return (c, pre);
    }

    private static async Task<string> CsrfToken(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var token = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        return token!;
    }

    private static HttpRequestMessage Req(string method, string url, string? xsrf = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(method), url) { Content = JsonContent.Create(new { }) };
        if (xsrf is not null) req.Headers.Add(Header, xsrf);
        return req;
    }

    private async Task<DateTime> StoredExpiry(Guid userId)
    {
        await using var db = factory.CreateDbContext();
        return await db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null).Select(s => s.ExpiresAt).SingleAsync();
    }

    private static async Task<Guid> MeId(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("id").GetGuid();

    [Fact]
    public async Task StateChangingRequest_WithoutAntiForgeryHeader_Returns400()
    {
        var c = await LoggedInClient();
        await CsrfToken(c); // the cookie half alone is not enough

        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE", "post", "Delete" })
            foreach (var url in new[] { "/api/me/probe", "/api/admin/probe", "/API/ME/probe", "/Api/Admin/Probe" })
                Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req(method, url))).StatusCode);

        // A wrong or empty value is no better than a missing one.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req("POST", "/api/me/probe", "not-a-token"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req("POST", "/api/me/probe", ""))).StatusCode);

        // Logout and reset-password change sessions, so they need it too; the session survives.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req("POST", "/api/auth/logout"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req("POST", "/api/auth/reset-password"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task StateChangingRequest_WithHeader_Succeeds()
    {
        var c = await LoggedInClient();
        var token = await CsrfToken(c);

        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
        {
            var res = await c.SendAsync(Req(method, "/api/me/probe", token));
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authenticated").GetBoolean());
        }
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Req("POST", "/api/admin/probe", token))).StatusCode);

        // Safe methods need no header.
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/me/probe")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(Req("POST", "/api/auth/logout", token))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task AntiForgeryToken_IsBoundToTheUser()
    {
        var a = await LoggedInClient();
        var (b, beforeLogin) = await LoginFlow();
        var tokenA = await CsrfToken(a);

        // A token fetched by this browser before login no longer works once logged in.
        Assert.Equal(HttpStatusCode.BadRequest, (await b.SendAsync(Req("POST", "/api/me/probe", beforeLogin))).StatusCode);
        // Another user's token does not work either.
        Assert.Equal(HttpStatusCode.BadRequest, (await b.SendAsync(Req("POST", "/api/me/probe", tokenA))).StatusCode);
        var tokenB = await CsrfToken(b);
        Assert.Equal(HttpStatusCode.OK, (await b.SendAsync(Req("POST", "/api/me/probe", tokenB))).StatusCode);

        // Anonymous requests can be protected too.
        var anonymous = factory.NewClient();
        var anonToken = await CsrfToken(anonymous);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.SendAsync(Req("POST", "/api/me/probe", anonToken))).StatusCode);
    }

    [Fact]
    public async Task ExpiredSession_IsRejected()
    {
        var c = await LoggedInClient();
        var id = await MeId(c);
        var expiry = await StoredExpiry(id);

        factory.Clock.Advance(SessionService.Lifetime + TimeSpan.FromMinutes(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
        // Reads see a guest; writes carrying the dead cookie get 401 even with a fresh token.
        var read = await c.GetAsync("/api/me/probe");
        Assert.False((await read.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authenticated").GetBoolean());
        var token = await CsrfToken(c);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Req("POST", "/api/me/probe", token))).StatusCode);
        // An expired session is never revived by activity.
        Assert.Equal(expiry, await StoredExpiry(id));
    }

    [Fact]
    public async Task SlidingSession_ExtendsExpiryOnActivity()
    {
        var c = await LoggedInClient();
        var id = await MeId(c);
        var first = await StoredExpiry(id);

        factory.Clock.Advance(TimeSpan.FromDays(2));
        var res = await c.GetAsync("/api/me/probe");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cookie = Assert.Single(res.Headers.GetValues("Set-Cookie"), h => h.StartsWith("mw_session="));
        var renewed = await StoredExpiry(id);
        Assert.InRange((renewed - first).TotalDays, 1.99, 2.01);
        var expires = DateTimeOffset.Parse(cookie.Split(';', StringSplitOptions.TrimEntries)
            .Single(p => p.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..]);
        Assert.InRange((expires - factory.Clock.GetUtcNow()).TotalDays, 13.9, 14.01);

        // 13 more days: past the original expiry, inside the renewed one.
        factory.Clock.Advance(TimeSpan.FromDays(13));
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task StateChangingRequest_WithDeadSessionCookie_Returns401()
    {
        // Expired: the token was fetched while the session was live.
        var expired = await LoggedInClient();
        var expiredToken = await CsrfToken(expired);
        factory.Clock.Advance(SessionService.Lifetime + TimeSpan.FromMinutes(1));
        var res = await expired.SendAsync(Req("POST", "/api/me/probe", expiredToken));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("", await res.Content.ReadAsStringAsync());

        // Revoked elsewhere (e.g. logout in another tab); the browser still holds the cookie.
        // Each request clears the dead cookie, so every case gets its own freshly revoked session.
        async Task<(HttpClient Client, string Token)> Revoked()
        {
            var client = await LoggedInClient();
            var userId = await MeId(client);
            var t = await CsrfToken(client);
            await RevokeAll(userId);
            return (client, t);
        }
        foreach (var method in new[] { "POST", "PUT", "PATCH", "DELETE" })
        {
            var (client, t) = await Revoked();
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Req(method, "/api/me/probe", t))).StatusCode);
        }
        var (noToken, _) = await Revoked();
        Assert.Equal(HttpStatusCode.Unauthorized, (await noToken.SendAsync(Req("POST", "/api/me/probe"))).StatusCode);
        var (revoked, _) = await Revoked();

        // Exempt endpoints keep their behaviour: login with the dead cookie reaches the endpoint
        // (its own generic failure body, not the middleware's empty 401) and can sign in again.
        var wrong = await revoked.PostAsJsonAsync("/api/auth/login", new { email = UniqueEmail(), password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Contains(AuthEndpoints.LoginFailedMessage, await wrong.Content.ReadAsStringAsync());
    }

    private async Task RevokeAll(Guid userId)
    {
        await using var db = factory.CreateDbContext();
        await db.Sessions.Where(s => s.UserId == userId)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.RevokedAt, DateTime.UtcNow));
    }

    [Fact]
    public async Task DeadSessionCookie_401_ClearsTheCookie()
    {
        var c = await LoggedInClient();
        var id = await MeId(c);
        var token = await CsrfToken(c);
        await RevokeAll(id);

        var res = await c.SendAsync(Req("POST", "/api/me/probe", token));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal("", await res.Content.ReadAsStringAsync());
        var cleared = Assert.Single(res.Headers.GetValues("Set-Cookie"), h => h.StartsWith("mw_session="));
        Assert.Contains("expires=Thu, 01 Jan 1970", cleared, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cleared, StringComparison.OrdinalIgnoreCase);
        // The browser dropped it, so the next write is an ordinary guest request.
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Req("POST", "/api/me/probe", await CsrfToken(c)))).StatusCode);
    }

    [Fact]
    public async Task AccountRecovery_WithDeadSessionCookie_IsNotBlocked()
    {
        var c = await LoggedInClient();
        var id = await MeId(c);
        string email;
        await using (var db = factory.CreateDbContext())
            email = await db.Users.Where(u => u.Id == id).Select(u => u.Email).SingleAsync();
        await RevokeAll(id); // e.g. a password reset done in another browser
        var token = await CsrfToken(c); // fetched while still holding the dead cookie

        var forgot = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password") { Content = JsonContent.Create(new { email }) };
        forgot.Headers.Add(Header, token);
        Assert.Equal(HttpStatusCode.Accepted, (await c.SendAsync(forgot)).StatusCode);

        var resetToken = Regex.Match(factory.Emails.Sent.Last(m => m.To == email && m.Body.Contains("/reset-password")).Body,
            @"/reset-password\?token=([A-Za-z0-9_-]+)").Groups[1].Value;
        var reset = new HttpRequestMessage(HttpMethod.Post, "/api/auth/reset-password")
            { Content = JsonContent.Create(new { token = resetToken, newPassword = "brand new password" }) };
        reset.Headers.Add(Header, token);
        Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(reset)).StatusCode);

        // Recovery endpoints still need the anti-forgery header.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Req("POST", "/api/auth/forgot-password"))).StatusCode);
    }

    [Fact]
    public async Task StateChangingRequest_WithoutCookieOrToken_StillReturns400()
    {
        var guest = factory.NewClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.SendAsync(Req("POST", "/api/me/probe"))).StatusCode);
    }

    [Fact]
    public async Task RejectedRequest_DoesNotExtendSession()
    {
        var c = await LoggedInClient();
        var id = await MeId(c);
        var first = await StoredExpiry(id);
        await CsrfToken(c);

        factory.Clock.Advance(TimeSpan.FromDays(2));
        var res = await c.SendAsync(Req("POST", "/api/me/probe"));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.False(res.Headers.TryGetValues("Set-Cookie", out var set) && set.Any(h => h.StartsWith("mw_session=")));
        Assert.Equal(first, await StoredExpiry(id));
    }

    [Fact]
    public async Task Development_OverPlainHttp_CsrfTokenIsIssuedAndAccepted()
    {
        // The dev stack serves the API on http://localhost:5080 behind the Vite proxy.
        var c = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"),
        });
        var res = await c.GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cookie = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_xsrf="));
        Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
        var token = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;

        var forgot = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
            { Content = JsonContent.Create(new { email = UniqueEmail() }) };
        forgot.Headers.Add(Header, token);
        Assert.True((await c.SendAsync(forgot)).IsSuccessStatusCode);
    }

    [Fact]
    public async Task Development_OverHttps_CsrfCookieIsSecure()
    {
        var res = await factory.NewClient().GetAsync("/api/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("secure", res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith("mw_xsrf=")),
            StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Production", Microsoft.AspNetCore.Http.CookieSecurePolicy.Always)]
    [InlineData("Staging", Microsoft.AspNetCore.Http.CookieSecurePolicy.Always)]
    [InlineData("Development", Microsoft.AspNetCore.Http.CookieSecurePolicy.SameAsRequest)]
    public void CsrfCookie_IsSecureOnlyOutsideDevelopment(string environment, Microsoft.AspNetCore.Http.CookieSecurePolicy expected)
    {
        var services = new ServiceCollection();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(
            new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment });
        services.AddLogging();
        services.AddMusicWebAntiForgery();
        var options = services.BuildServiceProvider()
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>>().Value;
        Assert.Equal(expected, options.Cookie.SecurePolicy);
    }
}
