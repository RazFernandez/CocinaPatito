namespace MichiPey.Api.Infrastructure;

/// <summary>Cross-origin access for browser clients (section <c>MichiPey:Cors</c>). Mobile apps do not need it.</summary>
public sealed class ApiCorsOptions
{
    /// <summary>Exact origins allowed, e.g. <c>https://app.example.com</c>. Empty (default): CORS stays off.</summary>
    public IReadOnlyList<string> AllowedOrigins { get; set; } = [];
}
