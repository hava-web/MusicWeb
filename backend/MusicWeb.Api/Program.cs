using Microsoft.EntityFrameworkCore;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Data;
using MusicWeb.Api.Email;

const string DefaultConnectionString = "Host=localhost;Port=5432;Database=musicweb;Username=musicweb;Password=musicweb";

var builder = WebApplication.CreateBuilder(args);

// Resolved lazily so test hosts can override ConnectionStrings:Default.
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default") ?? DefaultConnectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IEmailSender, ConsoleEmailSender>();
builder.Services.AddPasswordAuth(builder.Configuration);
builder.Services.AddGoogleAuth(builder.Configuration);

var app = builder.Build();

// Build the dummy bcrypt hash at startup rather than on the first login.
app.Services.GetRequiredService<PasswordHashing>();

// Explicit so the middleware below can read the routed endpoint's metadata.
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<CurrentUserMiddleware>();
app.UseAntiForgeryCheck();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapPasswordAuth();
app.MapGoogleAuth();

app.Run();

public partial class Program { }
