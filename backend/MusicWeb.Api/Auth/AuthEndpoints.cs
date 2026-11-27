using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MusicWeb.Api.Domain;

namespace MusicWeb.Api.Auth;

public sealed record RegisterRequest(string? Email, string? Password, string? DisplayName);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record TokenRequest(string? Token);
public sealed record EmailRequest(string? Email);
public sealed record ResetPasswordRequest(string? Token, string? NewPassword);
public sealed record MessageResponse(string Message);
public sealed record MeResponse(Guid Id, string Email, string DisplayName, string Role, string AuthProvider);

/// <summary>Per-normalised-email login limiter. Partitions for idle keys are dropped by the runtime.</summary>
public sealed class LoginEmailRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public LoginEmailRateLimiter(IOptions<AuthOptions> options)
    {
        var o = options.Value.RateLimit;
        _limiter = PartitionedRateLimiter.Create<string, string>(email =>
            RateLimitPartition.GetSlidingWindowLimiter(email, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = o.LoginPerEmailPermitLimit,
                Window = o.LoginPerEmailWindow,
                SegmentsPerWindow = 3,
                QueueLimit = 0,
            }));
    }

    public bool TryAcquire(string normalizedEmail)
    {
        using var lease = _limiter.AttemptAcquire(normalizedEmail);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}

public static class AuthEndpoints
{
    public const string LoginIpPolicy = "auth-login-ip";
    public const string AuthIpPolicy = "auth-ip";

    public const string LoginFailedMessage = "Email hoặc mật khẩu không đúng.";
    public const string RegisterAcceptedMessage =
        "Nếu có thể đăng ký với email này, chúng tôi đã gửi liên kết xác minh. Nếu bạn đã có tài khoản, hãy thử đăng nhập.";
    public const string ForgotAcceptedMessage =
        "Nếu email này có tài khoản, chúng tôi đã gửi liên kết đặt lại mật khẩu.";
    public const string TooManyRequestsMessage = "Bạn đã thử quá nhiều lần. Vui lòng thử lại sau.";

    public static IServiceCollection AddPasswordAuth(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<AuthOptions>(config.GetSection("Auth"));
        services.AddSingleton<PasswordHashing>();
        services.AddSingleton<LoginEmailRateLimiter>();
        services.AddScoped<SessionService>();
        services.AddScoped<CurrentUser>();
        services.AddMusicWebAntiForgery();
        services.AddScoped<PasswordAuthService>();

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = (ctx, ct) =>
                new ValueTask(ctx.HttpContext.Response.WriteAsJsonAsync(new MessageResponse(TooManyRequestsMessage), ct));
            o.AddPolicy(LoginIpPolicy, ctx => IpPartition(ctx, r => (r.LoginPerIpPermitLimit, r.LoginPerIpWindow)));
            o.AddPolicy(AuthIpPolicy, ctx => IpPartition(ctx, r => (r.AuthPerIpPermitLimit, r.AuthPerIpWindow)));
        });
        return services;
    }

    private static RateLimitPartition<string> IpPartition(HttpContext ctx, Func<RateLimitOptions, (int Limit, TimeSpan Window)> pick)
    {
        var (limit, window) = pick(ctx.RequestServices.GetRequiredService<IOptions<AuthOptions>>().Value.RateLimit);
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetSlidingWindowLimiter(ip, _ => new SlidingWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = window,
            SegmentsPerWindow = 5,
            QueueLimit = 0,
        });
    }

    public static IEndpointRouteBuilder MapPasswordAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth");

        g.MapPost("/register", async (RegisterRequest req, PasswordAuthService auth) =>
        {
            var outcome = await auth.RegisterAsync(req.Email, req.Password, req.DisplayName);
            return outcome switch
            {
                RegisterOutcome.Accepted => Results.Json(new MessageResponse(RegisterAcceptedMessage), statusCode: StatusCodes.Status202Accepted),
                RegisterOutcome.InvalidPassword => Results.BadRequest(new MessageResponse($"Mật khẩu phải có từ {PasswordHashing.MinLength} đến {PasswordHashing.MaxLength} ký tự.")),
                RegisterOutcome.InvalidEmail => Results.BadRequest(new MessageResponse("Email không hợp lệ.")),
                _ => Results.BadRequest(new MessageResponse($"Tên hiển thị phải có từ 1 đến {PasswordAuthService.MaxDisplayNameLength} ký tự.")),
            };
        }).RequireRateLimiting(AuthIpPolicy)
          // Not session-bound: acts on no cookie authority and reveals nothing (always the same 202).
          .WithMetadata(new SkipAntiForgeryCheckAttribute());

        g.MapPost("/verify-email", async (TokenRequest req, PasswordAuthService auth) =>
            await auth.VerifyEmailAsync(req.Token)
                ? Results.NoContent()
                : Results.BadRequest(new MessageResponse("Liên kết xác minh không hợp lệ hoặc đã hết hạn.")))
            .RequireRateLimiting(AuthIpPolicy)
            .WithMetadata(new NotSessionBoundAttribute());

        g.MapPost("/login", async (LoginRequest req, HttpContext http, PasswordAuthService auth,
            SessionService sessions, LoginEmailRateLimiter emailLimiter) =>
        {
            var email = PasswordAuthService.NormalizeEmail(req.Email);
            // Cap the key so oversized input cannot bloat the limiter; such emails are invalid anyway.
            if (!emailLimiter.TryAcquire(email.Length <= PasswordAuthService.MaxEmailLength ? email : "<oversized>"))
                return Results.Json(new MessageResponse(TooManyRequestsMessage), statusCode: StatusCodes.Status429TooManyRequests);

            var user = await auth.LoginAsync(email, req.Password);
            if (user is null)
                return Results.Json(new MessageResponse(LoginFailedMessage), statusCode: StatusCodes.Status401Unauthorized);

            // One session per browser (spec 5.4): replace any session this browser already holds.
            await sessions.RevokeAsync(SessionService.ReadCookie(http.Request));
            var (token, expires) = await sessions.CreateAsync(user.Id);
            SessionService.WriteCookie(http.Response, token, expires);
            return Results.NoContent();
        }).RequireRateLimiting(LoginIpPolicy)
          // Exempt by ruling: the caller has no session yet. Forged cross-site logins are blocked by the
          // JSON-only body (a cross-origin application/json POST needs a CORS preflight, which we never grant).
          .WithMetadata(new SkipAntiForgeryCheckAttribute());

        g.MapPost("/logout", async (HttpContext http, SessionService sessions) =>
        {
            await sessions.RevokeAsync(SessionService.ReadCookie(http.Request));
            SessionService.ClearCookie(http.Response);
            return Results.NoContent();
        });

        g.MapGet("/me", (CurrentUser current) =>
        {
            if (current.User is not { } u) return Results.Unauthorized();
            return Results.Ok(new MeResponse(u.Id, u.Email, u.DisplayName, u.Role.ToString(), u.AuthProvider.ToString()));
        });

        g.MapCsrfToken();

        g.MapPost("/forgot-password", async (EmailRequest req, PasswordAuthService auth) =>
        {
            await auth.ForgotPasswordAsync(req.Email);
            return Results.Json(new MessageResponse(ForgotAcceptedMessage), statusCode: StatusCodes.Status202Accepted);
        }).RequireRateLimiting(AuthIpPolicy)
          .WithMetadata(new NotSessionBoundAttribute());

        g.MapPost("/reset-password", async (ResetPasswordRequest req, PasswordAuthService auth) =>
            await auth.ResetPasswordAsync(req.Token, req.NewPassword) switch
            {
                ResetOutcome.Done => Results.NoContent(),
                ResetOutcome.InvalidPassword => Results.BadRequest(new MessageResponse($"Mật khẩu phải có từ {PasswordHashing.MinLength} đến {PasswordHashing.MaxLength} ký tự.")),
                _ => Results.BadRequest(new MessageResponse("Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.")),
            }).RequireRateLimiting(AuthIpPolicy)
            .WithMetadata(new NotSessionBoundAttribute());

        return app;
    }
}
