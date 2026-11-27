using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Tests;

/// <summary>Maps ID tokens to identities; any other token is rejected as Google's validator would.</summary>
public sealed class FakeGoogleTokenValidator : IGoogleTokenValidator
{
    public ConcurrentDictionary<string, GoogleIdentity> Tokens { get; } = new();

    /// <summary>Tokens whose validation throws this exception (e.g. Google's keys unreachable).</summary>
    public ConcurrentDictionary<string, Exception> Failures { get; } = new();

    public Task<GoogleIdentity> ValidateAsync(string idToken) =>
        Failures.TryGetValue(idToken, out var failure) ? Task.FromException<GoogleIdentity>(failure)
        : Tokens.TryGetValue(idToken, out var id)
            ? Task.FromResult(id)
            : throw new InvalidGoogleTokenException("unknown test token");
}

/// <summary>Stands in for Google's token endpoint: code "X" yields ID token "id-token-X".</summary>
public sealed class FakeGoogleCodeExchanger : IGoogleCodeExchanger
{
    public ConcurrentQueue<(string Code, string Verifier, string RedirectUri)> Calls { get; } = new();

    public Task<string?> ExchangeCodeAsync(string code, string codeVerifier, string redirectUri, CancellationToken ct)
    {
        Calls.Enqueue((code, codeVerifier, redirectUri));
        return Task.FromResult<string?>(code.StartsWith("bad-") ? null : "id-token-" + code);
    }
}

public sealed class GoogleApiFactory : AuthApiFactory
{
    public const string ClientId = "test-client-id.apps.googleusercontent.com";

    public FakeGoogleTokenValidator Validator { get; } = new();
    public FakeGoogleCodeExchanger Exchanger { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Google:ClientId", ClientId);
        builder.UseSetting("Google:ClientSecret", "test-secret-not-real");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IGoogleTokenValidator>();
            s.AddSingleton<IGoogleTokenValidator>(Validator);
            s.RemoveAll<IGoogleCodeExchanger>();
            s.AddSingleton<IGoogleCodeExchanger>(Exchanger);
        });
    }
}

public class GoogleAuthTests(GoogleApiFactory factory) : IClassFixture<GoogleApiFactory>
{
    private const string OAuthCookie = "mw_oauth";

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    /// <summary>Registers what Google would return for <paramref name="code"/>.</summary>
    private string Code(GoogleIdentity identity)
    {
        var code = Unique("code");
        factory.Validator.Tokens["id-token-" + code] = identity;
        return code;
    }

    private sealed record Started(string State, string Challenge, string CookieHeader, string SetCookie, Uri Location);

    private static async Task<Started> Start(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/google/start");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        var location = res.Headers.Location!;
        var q = HttpUtility.ParseQueryString(location.Query);
        var setCookie = res.Headers.GetValues("Set-Cookie").Single(h => h.StartsWith(OAuthCookie + "="));
        return new Started(q["state"]!, q["code_challenge"]!, setCookie.Split(';')[0], setCookie, location);
    }

    private static Task<HttpResponseMessage> Callback(HttpClient c, string code, string? state, string? cookie = null)
    {
        var url = $"/api/auth/google/callback?code={Uri.EscapeDataString(code)}"
            + (state is null ? "" : $"&state={Uri.EscapeDataString(state)}");
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return c.SendAsync(req);
    }

    private static bool SetsSession(HttpResponseMessage res) =>
        res.Headers.TryGetValues("Set-Cookie", out var v)
        && v.Any(h => h.StartsWith("mw_session=") && !h.StartsWith("mw_session=;"));

    private async Task<HttpResponseMessage> SignIn(HttpClient c, GoogleIdentity identity)
    {
        var started = await Start(c);
        return await Callback(c, Code(identity), started.State);
    }

    private async Task<User?> GoogleUser(string sub)
    {
        await using var db = factory.CreateDbContext();
        return await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.AuthProvider == AuthProvider.Google && u.ProviderSubject == sub);
    }

    private static async Task<JsonElement> Me(HttpClient c)
    {
        var res = await c.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Start_RedirectsToGoogleWithPkceAndState()
    {
        var c = factory.NewClient();
        var s = await Start(c);

        Assert.Equal("accounts.google.com", s.Location.Host);
        Assert.Equal("https", s.Location.Scheme);
        var q = HttpUtility.ParseQueryString(s.Location.Query);
        Assert.Equal("code", q["response_type"]);
        Assert.Equal(GoogleApiFactory.ClientId, q["client_id"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Contains("openid", q["scope"]!.Split(' '));
        Assert.Contains("email", q["scope"]!.Split(' '));
        Assert.EndsWith("/api/auth/google/callback", q["redirect_uri"]);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", s.State);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", s.Challenge);

        var flags = s.SetCookie.ToLowerInvariant();
        Assert.Contains("httponly", flags);
        Assert.Contains("secure", flags);
        Assert.Contains("samesite=lax", flags);
        Assert.Contains("path=/api/auth/google", flags);
        // The state and verifier are sealed, not readable in the cookie.
        Assert.DoesNotContain(s.State, s.CookieHeader);

        // Each start gets fresh values.
        var again = await Start(factory.NewClient());
        Assert.NotEqual(s.State, again.State);
        Assert.NotEqual(s.Challenge, again.Challenge);
    }

    [Fact]
    public async Task Callback_NewGoogleSub_CreatesGoogleAccount()
    {
        var c = factory.NewClient();
        var sub = Unique("sub");
        var email = $"{Unique("g")}@gmail.com";
        var started = await Start(c);
        var code = Code(new GoogleIdentity(sub, email, true, "Google Person"));

        var res = await Callback(c, code, started.State);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location!.OriginalString);
        Assert.True(SetsSession(res));

        var user = await GoogleUser(sub);
        Assert.NotNull(user);
        Assert.Equal(email, user.Email);
        Assert.Equal("Google Person", user.DisplayName);
        Assert.Null(user.PasswordHash);
        Assert.NotNull(user.EmailVerifiedAt);
        Assert.Equal(UserRole.Listener, user.Role);

        // PKCE: the verifier sent to Google's token endpoint matches the challenge sent to the browser.
        var call = factory.Exchanger.Calls.Single(x => x.Code == code);
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(call.Verifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(started.Challenge, challenge);
        Assert.EndsWith("/api/auth/google/callback", call.RedirectUri);

        var me = await Me(c);
        Assert.Equal(user.Id, me.GetProperty("id").GetGuid());
        Assert.Equal("Google", me.GetProperty("authProvider").GetString());
    }

    [Fact]
    public async Task Callback_SameSubDifferentEmail_UpdatesEmailAndKeepsAccount()
    {
        var sub = Unique("sub");
        var first = await SignIn(factory.NewClient(), new GoogleIdentity(sub, $"{Unique("old")}@gmail.com", true, "Person"));
        Assert.Equal("/", first.Headers.Location!.OriginalString);
        var before = (await GoogleUser(sub))!;

        var newEmail = $"{Unique("new")}@gmail.com";
        var c = factory.NewClient();
        var second = await SignIn(c, new GoogleIdentity(sub, newEmail, true, "Person"));

        Assert.Equal("/", second.Headers.Location!.OriginalString);
        var after = (await GoogleUser(sub))!;
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(newEmail, after.Email);
        Assert.Equal(before.CreatedAt, after.CreatedAt);
        Assert.Equal(before.Id, (await Me(c)).GetProperty("id").GetGuid());

        await using var db = factory.CreateDbContext();
        Assert.Equal(1, await db.Users.CountAsync(u => u.AuthProvider == AuthProvider.Google && u.ProviderSubject == sub));
    }

    [Fact]
    public async Task Callback_UnverifiedEmail_IsRejected()
    {
        // A brand-new sub with an unverified email: no account, no session.
        var c = factory.NewClient();
        var sub = Unique("sub");
        var res = await SignIn(c, new GoogleIdentity(sub, $"{Unique("u")}@example.com", false, "Unverified"));

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/login?error=google_unverified", res.Headers.Location!.OriginalString);
        Assert.False(SetsSession(res));
        Assert.Null(await GoogleUser(sub));
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);

        // An existing account whose Google email is now unverified: rejected, and its email is unchanged.
        var known = Unique("sub");
        var verifiedEmail = $"{Unique("v")}@gmail.com";
        await SignIn(factory.NewClient(), new GoogleIdentity(known, verifiedEmail, true, "Known"));
        var c2 = factory.NewClient();
        var res2 = await SignIn(c2, new GoogleIdentity(known, $"{Unique("x")}@example.com", false, "Known"));

        Assert.Equal("/login?error=google_unverified", res2.Headers.Location!.OriginalString);
        Assert.False(SetsSession(res2));
        Assert.Equal(verifiedEmail, (await GoogleUser(known))!.Email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c2.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Callback_SameEmailAsPasswordAccount_CreatesSeparateAccount()
    {
        var email = $"{Unique("shared")}@gmail.com";
        var passwordUser = new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            ProviderSubject = email,
            DisplayName = "Password Person",
            AuthProvider = AuthProvider.Password,
            PasswordHash = "$2a$12$notarealhashnotarealhashnotarealhashnotarealhashnotare",
            EmailVerifiedAt = DateTime.UtcNow,
            Role = UserRole.Listener,
            CreatedAt = DateTime.UtcNow,
        };
        await using (var db = factory.CreateDbContext())
        {
            db.Users.Add(passwordUser);
            await db.SaveChangesAsync();
        }

        var c = factory.NewClient();
        var sub = Unique("sub");
        var res = await SignIn(c, new GoogleIdentity(sub, email, true, "Google Person"));

        Assert.Equal("/", res.Headers.Location!.OriginalString);
        var google = (await GoogleUser(sub))!;
        Assert.NotEqual(passwordUser.Id, google.Id);
        Assert.Equal(email, google.Email);
        Assert.Equal(google.Id, (await Me(c)).GetProperty("id").GetGuid());

        await using var check = factory.CreateDbContext();
        var pw = await check.Users.AsNoTracking().SingleAsync(u => u.Id == passwordUser.Id);
        Assert.Equal(passwordUser.PasswordHash, pw.PasswordHash);
        Assert.Equal("Password Person", pw.DisplayName);
        Assert.Equal(2, await check.Users.CountAsync(u => u.Email == email));
    }

    [Fact]
    public async Task Callback_InvalidState_Returns400()
    {
        var callsBefore = factory.Exchanger.Calls.Count;

        // No oauth cookie at all.
        var noCookie = factory.NewClient(handleCookies: false);
        var r1 = await Callback(noCookie, Code(new GoogleIdentity(Unique("sub"), "a@gmail.com", true, null)), Unique("state"));
        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.False(SetsSession(r1));

        // A valid cookie but a different state in the query (login CSRF / injected code).
        var c = factory.NewClient(handleCookies: false);
        var s = await Start(c);
        var r2 = await Callback(c, Code(new GoogleIdentity(Unique("sub"), "b@gmail.com", true, null)), SecureTokens.NewToken(), s.CookieHeader);
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.False(SetsSession(r2));

        // State missing from the query.
        var s3 = await Start(c);
        var r3 = await Callback(c, Code(new GoogleIdentity(Unique("sub"), "c@gmail.com", true, null)), null, s3.CookieHeader);
        Assert.Equal(HttpStatusCode.BadRequest, r3.StatusCode);

        // A tampered cookie.
        var s4 = await Start(c);
        var r4 = await Callback(c, Code(new GoogleIdentity(Unique("sub"), "d@gmail.com", true, null)), s4.State, s4.CookieHeader + "x");
        Assert.Equal(HttpStatusCode.BadRequest, r4.StatusCode);

        // Google is never contacted without a valid state.
        Assert.Equal(callsBefore, factory.Exchanger.Calls.Count);
    }

    [Fact]
    public async Task Callback_ReusedState_Returns400()
    {
        var c = factory.NewClient(handleCookies: false);
        var s = await Start(c);
        var sub = Unique("sub");

        var first = await Callback(c, Code(new GoogleIdentity(sub, $"{Unique("r")}@gmail.com", true, null)), s.State, s.CookieHeader);
        Assert.Equal("/", first.Headers.Location!.OriginalString);
        // The callback clears the oauth cookie.
        Assert.Contains(first.Headers.GetValues("Set-Cookie"), h => h.StartsWith(OAuthCookie + "=;"));

        // Replaying the same cookie and state (with any code) is refused server side.
        var replay = await Callback(c, Code(new GoogleIdentity(Unique("sub"), $"{Unique("r")}@gmail.com", true, null)), s.State, s.CookieHeader);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        Assert.False(SetsSession(replay));
    }

    [Fact]
    public async Task Callback_ExpiredState_Returns400()
    {
        var c = factory.NewClient(handleCookies: false);
        var s = await Start(c);
        factory.Clock.Advance(TimeSpan.FromMinutes(11));
        try
        {
            var res = await Callback(c, Code(new GoogleIdentity(Unique("sub"), "e@gmail.com", true, null)), s.State, s.CookieHeader);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.False(SetsSession(res));
        }
        finally
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(-11));
        }
    }

    [Fact]
    public async Task Callback_GoogleKeysUnreachable_RedirectsToGoogleFailed()
    {
        var c = factory.NewClient();
        var s = await Start(c);
        var code = Unique("code");
        factory.Validator.Failures["id-token-" + code] = new HttpRequestException("keys endpoint unreachable");
        var res = await Callback(c, code, s.State);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/login?error=google_failed", res.Headers.Location!.OriginalString);
        Assert.False(SetsSession(res));

        s = await Start(c);
        code = Unique("code");
        factory.Validator.Failures["id-token-" + code] = new TaskCanceledException("timed out");
        res = await Callback(c, code, s.State);
        Assert.Equal("/login?error=google_failed", res.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Callback_GoogleFailures_RedirectToGoogleFailed()
    {
        // User denied consent at Google.
        var c = factory.NewClient();
        var s = await Start(c);
        var denied = await c.GetAsync($"/api/auth/google/callback?error=access_denied&state={s.State}");
        Assert.Equal("/login?error=google_failed", denied.Headers.Location!.OriginalString);
        Assert.False(SetsSession(denied));

        // The token endpoint refuses the code.
        s = await Start(c);
        var badCode = await Callback(c, "bad-" + Unique("code"), s.State);
        Assert.Equal("/login?error=google_failed", badCode.Headers.Location!.OriginalString);
        Assert.False(SetsSession(badCode));

        // The ID token fails validation (signature, iss, aud or exp).
        s = await Start(c);
        var badToken = await Callback(c, Unique("unregistered"), s.State);
        Assert.Equal("/login?error=google_failed", badToken.Headers.Location!.OriginalString);
        Assert.False(SetsSession(badToken));

        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Callback_IsGetAndNeedsNoAntiForgeryHeader_AndReplacesExistingSession()
    {
        // Signed in already (as another Google account): the callback carries the session cookie but
        // no X-XSRF-TOKEN header, and must still succeed because GET is not subject to the check.
        var c = factory.NewClient();
        var firstSub = Unique("sub");
        await SignIn(c, new GoogleIdentity(firstSub, $"{Unique("a")}@gmail.com", true, null));
        var firstId = (await Me(c)).GetProperty("id").GetGuid();

        var started = await Start(c);
        var req = new HttpRequestMessage(HttpMethod.Get,
            $"/api/auth/google/callback?code={Code(new GoogleIdentity(Unique("sub"), $"{Unique("b")}@gmail.com", true, null))}&state={started.State}");
        Assert.False(req.Headers.Contains(AntiForgeryConfig.HeaderName));
        var res = await c.SendAsync(req);

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location!.OriginalString);
        var secondId = (await Me(c)).GetProperty("id").GetGuid();
        Assert.NotEqual(firstId, secondId);

        // One session per browser: the previous one was revoked.
        await using var db = factory.CreateDbContext();
        Assert.All(await db.Sessions.Where(x => x.UserId == firstId).ToListAsync(), x => Assert.NotNull(x.RevokedAt));
    }

    [Fact]
    public async Task Callback_PostIsNotAccepted()
    {
        var c = factory.NewClient();
        var res = await c.PostAsync("/api/auth/google/callback?code=x&state=y", null);
        Assert.NotEqual(HttpStatusCode.Redirect, res.StatusCode);
        Assert.False(SetsSession(res));
    }

    [Fact]
    public async Task Callback_LongNameAndNoName_AreHandled()
    {
        var longName = new string('n', 300);
        var sub1 = Unique("sub");
        Assert.Equal("/", (await SignIn(factory.NewClient(), new GoogleIdentity(sub1, $"{Unique("l")}@gmail.com", true, longName))).Headers.Location!.OriginalString);
        Assert.Equal(100, (await GoogleUser(sub1))!.DisplayName.Length);

        var sub2 = Unique("sub");
        var local = Unique("noname");
        Assert.Equal("/", (await SignIn(factory.NewClient(), new GoogleIdentity(sub2, $"{local}@gmail.com", true, null))).Headers.Location!.OriginalString);
        Assert.Equal(local, (await GoogleUser(sub2))!.DisplayName);
    }
}

public class GoogleJwtTokenValidatorTests
{
    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiIxIn0.")]
    public async Task MalformedOrUnsignedToken_IsRejected(string token)
    {
        var validator = new GoogleJwtTokenValidator(Microsoft.Extensions.Options.Options.Create(
            new GoogleOptions { ClientId = "id", ClientSecret = "secret" }));
        await Assert.ThrowsAsync<InvalidGoogleTokenException>(() => validator.ValidateAsync(token));
    }
}
