namespace MichiPey.Api.Infrastructure;

/// <summary>
/// Reverse proxy in front of the API (section <c>MichiPey:Proxy</c>). The client's address feeds the login
/// rate limit and the audit log, so it must come from a proxy the API trusts.
/// </summary>
public sealed class ProxyOptions
{
    /// <summary>
    /// Header that carries the client's address. Locally ngrok sends <c>X-Forwarded-For</c> (default); Railway's
    /// edge sends <c>X-Real-IP</c>.
    /// </summary>
    public string ClientIpHeader { get; set; } = "X-Forwarded-For";

    /// <summary>
    /// False (default): trust forwarded headers only from loopback (ngrok in the same container). True: trust them
    /// from any address. Use true only when the container is reachable solely through the host's edge proxy, as on
    /// Railway.
    /// </summary>
    public bool TrustAnyProxy { get; set; }
}
