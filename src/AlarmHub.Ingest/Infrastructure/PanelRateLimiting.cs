using System.Diagnostics.Metrics;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace AlarmHub.Ingest.Infrastructure;

/// <summary>
/// Limits how fast a single panel can push telemetry.
/// </summary>
/// <remarks>
/// A panel with a stuck retry loop or a misconfigured burst can otherwise fill the topic and push real
/// alarms behind thousands of heartbeats. The limit is per panel key, so one misbehaving device cannot
/// slow the others down; the answer is 429 with <c>Retry-After</c>, which panels already understand.
/// </remarks>
public sealed class PanelRateLimitOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "RateLimit";

    /// <summary>Requests allowed per panel within one window.</summary>
    public int PermitLimit { get; set; } = 120;

    /// <summary>Window length in seconds.</summary>
    public int WindowSeconds { get; set; } = 60;

    /// <summary>How many panel partitions to track at once.</summary>
    public int QueueLimit { get; set; }
}

/// <summary>Metrics for the ingestion endpoint.</summary>
public static class IngestMetrics
{
    /// <summary>Meter name exported through OpenTelemetry.</summary>
    public const string MeterName = "AlarmHub.Ingest";

    /// <summary>Counts the events refused by the rate limiter.</summary>
    public static readonly Counter<long> Throttled = new Meter(MeterName).CreateCounter<long>(
        "device_events_throttled",
        unit: "{event}",
        description: "Telemetry events refused because the panel exceeded its rate limit.");

    /// <summary>Counts the events stored and queued for processing.</summary>
    public static readonly Counter<long> Accepted = new Meter(MeterName).CreateCounter<long>(
        "device_events_accepted",
        unit: "{event}",
        description: "Telemetry events accepted from panels.");

    /// <summary>Counts the events a panel repeated; a retry is normal, a storm is not.</summary>
    public static readonly Counter<long> Duplicate = new Meter(MeterName).CreateCounter<long>(
        "device_events_duplicate",
        unit: "{event}",
        description: "Telemetry events ignored because the event id was already stored.");
}

/// <summary>Wires the per-panel limiter into the request pipeline.</summary>
public static class PanelRateLimiting
{
    /// <summary>Header that identifies the panel; it doubles as the partition key.</summary>
    public const string PanelKeyHeader = "X-Panel-Key";

    /// <summary>Adds the limiter to the service collection.</summary>
    /// <param name="services">Service collection.</param>
    /// <param name="configuration">Configuration holding the limits.</param>
    public static IServiceCollection AddPanelRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<PanelRateLimitOptions>(configuration.GetSection(PanelRateLimitOptions.SectionName));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.OnRejected = (context, _) =>
            {
                IngestMetrics.Throttled.Add(1);

                // Panels retry on their own schedule; telling them when is cheaper than a hot loop.
                context.HttpContext.Response.Headers.RetryAfter = "60";
                return ValueTask.CompletedTask;
            };

            options.AddPolicy("panel", httpContext =>
            {
                PanelRateLimitOptions limits = httpContext.RequestServices
                    .GetRequiredService<IOptions<PanelRateLimitOptions>>()
                    .Value;

                string key = httpContext.Request.Headers[PanelKeyHeader].ToString();

                // An empty key is rejected by the endpoint anyway; grouping those requests keeps a
                // scanner from creating a partition per invented key.
                string partition = string.IsNullOrWhiteSpace(key) ? "anonymous" : key;

                return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.PermitLimit,
                    Window = TimeSpan.FromSeconds(limits.WindowSeconds),
                    QueueLimit = limits.QueueLimit,
                    AutoReplenishment = true
                });
            });
        });

        return services;
    }
}

