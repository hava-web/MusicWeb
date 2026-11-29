using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MusicWeb.Api.Admin;
using MusicWeb.Api.Auth;
using MusicWeb.Api.Catalog;
using MusicWeb.Api.Data;
using MusicWeb.Api.Email;
using MusicWeb.Api.Hosting;
using MusicWeb.Api.Library;
using MusicWeb.Api.Media;

const string DefaultConnectionString = "Host=localhost;Port=5432;Database=musicweb;Username=musicweb;Password=musicweb";

var builder = WebApplication.CreateBuilder(args);

// Resolved lazily so test hosts can override ConnectionStrings:Default.
builder.Services.AddDbContext<AppDbContext>((sp, o) =>
    o.UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString("Default") ?? DefaultConnectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddEmailSender(builder.Environment.IsDevelopment());
builder.Services.AddMusicWebForwardedHeaders();
builder.Services.AddPasswordAuth(builder.Configuration);
builder.Services.AddGoogleAuth(builder.Configuration);
builder.Services.AddCatalog();
builder.Services.AddMedia(builder.Configuration);
builder.Services.AddLibrary();

var app = builder.Build();

// Fail fast on configuration that is only acceptable in Development (checked before touching the database).
EmailSenderSetup.EnsureConfigured(app.Services);
AuthOptions.EnsurePublicBaseUrl(app.Services.GetRequiredService<IOptions<AuthOptions>>().Value, app.Environment.IsDevelopment());

// Build the dummy bcrypt hash at startup rather than on the first login.
app.Services.GetRequiredService<PasswordHashing>();

// Seed the admin at startup (Development: skipped with a warning when unconfigured; elsewhere a
// missing ADMIN_EMAIL / ADMIN_PASSWORD fails startup). `dotnet run -- seed-admin` seeds and exits.
await using (var scope = app.Services.CreateAsyncScope())
{
    var sp = scope.ServiceProvider;
    var db = sp.GetRequiredService<AppDbContext>();
    // Deliberate MVP choice: migrate at startup in every environment (cost: a bad migration blocks startup).
    await db.Database.MigrateAsync();
    await AdminSeeder.EnsureAdminAsync(
        db, app.Configuration, sp.GetRequiredService<PasswordHashing>(),
        sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<ILoggerFactory>().CreateLogger("AdminSeeder"),
        app.Environment.IsDevelopment());
}
if (args.Contains("seed-admin")) return;

// Before anything that reads the scheme or client IP (anti-forgery cookie, rate limits); trusts only Proxy:* hosts.
app.UseForwardedHeaders();
// Explicit so the middleware below can read the routed endpoint's metadata.
app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<CurrentUserMiddleware>();
app.UseAntiForgeryCheck();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapPasswordAuth();
app.MapGoogleAuth();
app.MapCatalog();
app.MapStreaming();
app.MapImages();
app.MapLibrary();
var admin = app.MapGroup("/api/admin").RequireAdmin();
admin.MapGet("/ping", () => Results.Ok(new { status = "ok" }));
admin.MapAdminUploads();
admin.MapAdminArtistsAndAlbums();
admin.MapAdminGenresAndTracks();
admin.MapAdminShelves();

app.Run();

public partial class Program { }
