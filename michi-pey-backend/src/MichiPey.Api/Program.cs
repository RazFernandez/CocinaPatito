using System.Net;
using System.Threading.RateLimiting;
using MichiPey.Api.Contracts;
using MichiPey.Api.Endpoints;
using MichiPey.Api.Infrastructure;
using MichiPey.Api.Realtime;
using MichiPey.Application;
using MichiPey.Infrastructure;
using MichiPey.Infrastructure.Messaging;
using MichiPey.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Wolverine;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = 1024 * 1024;
});

builder.Services
    .AddMichiPeyApplication(configuration)
    .AddMichiPeyInfrastructure(configuration, "michipey-api", withMessaging: true);

builder.Host.UseWolverine(opts => WolverineSetup.Configure(
    opts, MessagingRole.Api,
    configuration.GetOptions<DatabaseOptions>("MichiPey:Database"),
    configuration.GetOptions<RabbitMqOptions>("MichiPey:RabbitMq")));

builder.Services.AddSingleton<BillEventHub>();

builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.TypeInfoResolverChain.Insert(0, ApiJsonContext.Default));
builder.Services.AddProblemDetails(problems => problems.CustomizeProblemDetails = ctx =>
    ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ApiErrorHandler>();

// Authentication: ES256 JWT access tokens; every endpoint requires it unless marked AllowAnonymous.
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(jwt =>
    {
        jwt.MapInboundClaims = false;
        jwt.RequireHttpsMetadata = false;   // TLS is terminated by ngrok locally and by the host in production
        jwt.TokenValidationParameters = JwtKeys.ValidationParameters(configuration.GetOptions<JwtOptions>("MichiPey:Jwt"));
    });
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// Brute-force protection for login and refresh: 5 attempts per minute per client IP (OWASP A07).
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.AddPolicy(Endpoints.LoginRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

// Client address and scheme from the reverse proxy. Locally ngrok runs inside the same container, so only
// loopback is trusted. On Railway the edge proxy is the only way in and puts the client's address in X-Real-IP.
var proxy = configuration.GetOptions<ProxyOptions>("MichiPey:Proxy");
builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
{
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    forwarded.ForwardedForHeaderName = proxy.ClientIpHeader;
    forwarded.ForwardLimit = 1;
    forwarded.KnownProxies.Clear();
    forwarded.KnownIPNetworks.Clear();
    if (!proxy.TrustAnyProxy)
    {
        forwarded.KnownProxies.Add(IPAddress.Loopback);
        forwarded.KnownProxies.Add(IPAddress.IPv6Loopback);
    }
});

// CORS only for browser clients (Flutter web); the Android app does not use it. Off unless origins are listed.
var cors = configuration.GetOptions<ApiCorsOptions>("MichiPey:Cors");
if (cors.AllowedOrigins.Count > 0)
{
    builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
        .WithOrigins([.. cors.AllowedOrigins])
        .WithMethods(HttpMethods.Get, HttpMethods.Post, HttpMethods.Patch)
        .WithHeaders("Authorization", "Content-Type")
        .WithExposedHeaders("Location", "Retry-After")));
}

builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("postgresql", tags: ["ready"]);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.Use(async (http, next) =>
{
    var headers = http.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers.CacheControl = "no-store";
    await next(http);
});

if (cors.AllowedOrigins.Count > 0)
{
    app.UseCors();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new() { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();
app.MapMichiPeyEndpoints();

await app.RunAsync();

/// <summary>Readiness: the API can open a connection to PostgreSQL.</summary>
internal sealed class DatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var command = dataSource.CreateCommand("SELECT 1");
            await command.ExecuteScalarAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (NpgsqlException)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
        }
    }
}
