using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MusicWeb.Api.Email;
using MusicWeb.Api.Hosting;
using Testcontainers.PostgreSql;

namespace MusicWeb.Api.Tests;

/// <summary>
/// Sets the connection's remote IP from a test header (TestServer has none, and the forwarded headers
/// middleware treats a missing remote IP as trusted), and answers unrouted /__scheme with the scheme seen.
/// </summary>
public sealed class RemoteIpStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((ctx, nxt) =>
        {
            ctx.Connection.RemoteIpAddress = IPAddress.Parse(ctx.Request.Headers[Header].FirstOrDefault() ?? "203.0.113.50");
            return nxt(ctx);
        });
        next(app);
        app.Run(ctx => ctx.Request.Path == "/__scheme"
            ? ctx.Response.WriteAsync($"{ctx.Request.Scheme} {ctx.Connection.RemoteIpAddress}")
            : Task.CompletedTask);
    };
}

public sealed class ProxyApiFactory : AuthApiFactory
{
    public const string TrustedProxy = "10.0.0.7";
    public const string TrustedNetwork = "10.20.0.0/16";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proxy:KnownProxies:0", TrustedProxy);
        builder.UseSetting("Proxy:KnownNetworks:0", TrustedNetwork);
        builder.ConfigureServices(s => s.AddTransient<IStartupFilter, RemoteIpStartupFilter>());
    }
}

public class ForwardedHeadersTests(ProxyApiFactory factory) : IClassFixture<ProxyApiFactory>
{
    private async Task<string> Scheme(string remoteIp)
    {
        var c = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost") });
        using var req = new HttpRequestMessage(HttpMethod.Get, "/__scheme");
        req.Headers.Add(RemoteIpStartupFilter.Header, remoteIp);
        req.Headers.Add("X-Forwarded-Proto", "https");
        req.Headers.Add("X-Forwarded-For", "198.51.100.9");
        var res = await c.SendAsync(req);
        return await res.Content.ReadAsStringAsync();
    }

    [Fact]
    public async Task ForwardedProto_FromTrustedProxy_SetsHttpsAndClientIp() =>
        Assert.Equal("https 198.51.100.9", await Scheme(ProxyApiFactory.TrustedProxy));

    [Fact]
    public async Task ForwardedProto_FromTrustedNetwork_SetsHttps() =>
        Assert.Equal("https 198.51.100.9", await Scheme("10.20.3.4"));

    [Fact]
    public async Task ForwardedHeaders_FromUntrustedSource_AreIgnored()
    {
        Assert.Equal("http 203.0.113.50", await Scheme("203.0.113.50"));
        // Loopback is not trusted once proxies are configured, even in Development.
        Assert.Equal("http 127.0.0.1", await Scheme("127.0.0.1"));
    }

    private static ForwardedHeadersOptions Apply(bool isDevelopment, params (string, string)[] settings)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(kv => new KeyValuePair<string, string?>(kv.Item1, kv.Item2))).Build();
        var o = new ForwardedHeadersOptions();
        ProxyConfig.Apply(o, config.GetSection(ProxyConfig.SectionName), isDevelopment);
        return o;
    }

    [Fact]
    public void ProxyConfig_Defaults_TrustNothingOutsideDevelopmentAndLoopbackInDevelopment()
    {
        var prod = Apply(false);
        Assert.Empty(prod.KnownProxies);
        Assert.Empty(prod.KnownIPNetworks);
        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, prod.ForwardedHeaders);

        var dev = Apply(true);
        Assert.Equal([IPAddress.Loopback, IPAddress.IPv6Loopback], dev.KnownProxies);
        Assert.Empty(dev.KnownIPNetworks);
    }

    [Fact]
    public void ProxyConfig_InvalidValues_Throw()
    {
        Assert.Throws<InvalidOperationException>(() => Apply(false, ("Proxy:KnownProxies:0", "not-an-ip")));
        Assert.Throws<InvalidOperationException>(() => Apply(false, ("Proxy:KnownNetworks:0", "10.0.0.0/99")));
    }
}

/// <summary>Development-only defaults (console email sender, localhost PublicBaseUrl) must not reach other environments.</summary>
public class StartupConfigTests
{
    private static WebApplicationFactory<Program> Host(string environment, Action<IWebHostBuilder>? configure = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            // Unreachable on purpose: these checks must fail before the database is touched.
            b.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1");
            configure?.Invoke(b);
        });

    private static InvalidOperationException StartupError(WebApplicationFactory<Program> host)
    {
        var e = Assert.ThrowsAny<Exception>(() => host.CreateClient());
        while (e is not InvalidOperationException && e.InnerException is not null) e = e.InnerException;
        return Assert.IsType<InvalidOperationException>(e);
    }

    private static void WithSender(IWebHostBuilder b) =>
        b.ConfigureServices(s => s.AddSingleton<IEmailSender>(new CapturingEmailSender()));

    [Fact]
    public async Task NonDevelopment_WithoutEmailSender_FailsStartup()
    {
        await using var host = Host("Production", b => b.UseSetting("Auth:PublicBaseUrl", "https://music.example.com"));
        Assert.Contains("No email sender is configured", StartupError(host).Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://localhost:5173")]
    [InlineData("https://127.0.0.1")]
    [InlineData("not a url")]
    public async Task NonDevelopment_WithLocalOrMissingPublicBaseUrl_FailsStartup(string? url)
    {
        await using var host = Host("Production", b =>
        {
            WithSender(b);
            if (url is not null) b.UseSetting("Auth:PublicBaseUrl", url);
        });
        Assert.Contains("Auth:PublicBaseUrl", StartupError(host).Message);
    }

    [Fact]
    public async Task NonDevelopment_WithSenderAndPublicUrl_PassesTheseChecks()
    {
        // Gets past both checks and fails later, at the (unreachable) database.
        await using var host = Host("Production", b =>
        {
            WithSender(b);
            b.UseSetting("Auth:PublicBaseUrl", "https://music.example.com");
        });
        var e = Assert.ThrowsAny<Exception>(() => host.CreateClient());
        Assert.DoesNotContain("No email sender", e.ToString());
        Assert.DoesNotContain("Auth:PublicBaseUrl", e.ToString());
    }

    [Fact]
    public async Task Development_StartsWithConsoleSenderAndLocalhostUrl()
    {
        await using var pg = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await pg.StartAsync();
        await using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseSetting("ConnectionStrings:Default", pg.GetConnectionString());
        });
        var res = await host.CreateClient().GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.IsType<ConsoleEmailSender>(host.Services.GetRequiredService<IEmailSender>());
    }
}
