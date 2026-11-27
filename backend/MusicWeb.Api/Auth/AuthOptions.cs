namespace MusicWeb.Api.Auth;

/// <summary>Bound from the "Auth" configuration section.</summary>
public sealed class AuthOptions
{
    /// <summary>Base URL of the web app; emailed links point here (e.g. {base}/verify-email?token=...).</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5173";

    public RateLimitOptions RateLimit { get; set; } = new();
}

public sealed class RateLimitOptions
{
    /// <summary>Login attempts per client IP per window.</summary>
    public int LoginPerIpPermitLimit { get; set; } = 20;
    public TimeSpan LoginPerIpWindow { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Login attempts per normalised email per window (counted whatever the outcome).</summary>
    public int LoginPerEmailPermitLimit { get; set; } = 5;
    public TimeSpan LoginPerEmailWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Register / verify / forgot / reset requests per client IP per window.</summary>
    public int AuthPerIpPermitLimit { get; set; } = 10;
    public TimeSpan AuthPerIpWindow { get; set; } = TimeSpan.FromMinutes(10);
}
