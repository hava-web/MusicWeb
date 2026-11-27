using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace MusicWeb.Api.Hosting;

/// <summary>
/// Forwarded headers (X-Forwarded-For, X-Forwarded-Proto) from a TLS-terminating reverse proxy, so
/// Request.Scheme and the client IP reflect the original request. Headers are honoured only from the
/// proxies in the "Proxy" section: <c>KnownProxies</c> (IP addresses) and <c>KnownNetworks</c> (CIDR).
/// Both default to empty, so nothing is trusted; Development with neither set trusts loopback only
/// (the Vite dev proxy).
/// </summary>
public static class ProxyConfig
{
    public const string SectionName = "Proxy";

    public static IServiceCollection AddMusicWebForwardedHeaders(this IServiceCollection services)
    {
        services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration, IHostEnvironment>(
            (o, config, env) => Apply(o, config.GetSection(SectionName), env.IsDevelopment()));
        return services;
    }

    public static void Apply(ForwardedHeadersOptions o, IConfiguration section, bool isDevelopment)
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // The framework defaults trust loopback; start from nothing and add only what is configured.
        o.KnownProxies.Clear();
        o.KnownIPNetworks.Clear();

        foreach (var value in section.GetSection("KnownProxies").Get<string[]>() ?? [])
        {
            if (!IPAddress.TryParse(value.Trim(), out var ip))
                throw new InvalidOperationException($"{SectionName}:KnownProxies: '{value}' is not an IP address.");
            o.KnownProxies.Add(ip);
        }
        foreach (var value in section.GetSection("KnownNetworks").Get<string[]>() ?? [])
        {
            if (!System.Net.IPNetwork.TryParse(value.Trim(), out var network))
                throw new InvalidOperationException($"{SectionName}:KnownNetworks: '{value}' is not a CIDR network.");
            o.KnownIPNetworks.Add(network);
        }

        if (isDevelopment && o.KnownProxies.Count == 0 && o.KnownIPNetworks.Count == 0)
        {
            o.KnownProxies.Add(IPAddress.Loopback);
            o.KnownProxies.Add(IPAddress.IPv6Loopback);
        }
    }
}
