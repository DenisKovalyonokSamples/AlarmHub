using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AlarmHub.Api.Infrastructure;

/// <summary>
/// Limits how fast one API client can call the operations endpoints.
/// </summary>
/// <remarks>
/// The console is a single client per operator session and the scripts use client credentials, so the
/// partition is the OAuth client id: one runaway script cannot starve the console of another team.
/// Health probes and the internal service-to-service routes are outside the limiter on purpose —
/// throttling a readiness probe would take the app out of rotation for the wrong reason.
/// </remarks>
public sealed class ApiRateLimitOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "RateLimit";

    /// <summary>Requests allowed per client within one window.</summary>
    public int PermitLimit { get; set; } = 300;

    /// <summary>Window length in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;
}

/// <summary>Wires the per-client limiter into the API pipeline.</summary>
public static class ApiRateLimiting
{
    /// <summary>Adds the limiter to the service collection.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration holding the limits.</param>
    public static IServiceCollection AddApiRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<ApiRateLimitOptions>(configuration.GetSection(ApiRateLimitOptions.SectionName));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = (context, _) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                // Only the public API is limited: probes and internal routes stay fast.
                if (!httpContext.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
                {
                    return RateLimitPartition.GetNoLimiter("unlimited");
                }

                ApiRateLimitOptions limits = httpContext.RequestServices
                    .GetRequiredService<IOptions<ApiRateLimitOptions>>()
                    .Value;

                string client = httpContext.User.FindFirstValue("client_id")
                    ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? httpContext.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";

                return RateLimitPartition.GetFixedWindowLimiter(client, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        return services;
    }
}
