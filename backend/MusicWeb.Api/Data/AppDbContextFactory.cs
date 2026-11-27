using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MusicWeb.Api.Data;

/// <summary>Design-time factory used by `dotnet ef`; not used at runtime.</summary>
public class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("MUSICWEB_DB")
                 ?? "Host=localhost;Port=5432;Database=musicweb;Username=musicweb;Password=musicweb";
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs).Options);
    }
}
