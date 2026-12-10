using System.Diagnostics;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AlarmHub.Api.Infrastructure;

/// <summary>
/// Readiness check for the API: the process is alive as long as it answers, but it is only useful if
/// it can reach its database.
/// </summary>
/// <remarks>
/// Liveness and readiness answer different questions. A container that cannot reach PostgreSQL should
/// be taken out of rotation without being restarted in a loop, which is exactly what two endpoints and
/// one database probe give you.
/// </remarks>
public sealed class DatabaseHealthCheck(AlarmHubDbContext dbContext) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();

        try
        {
            bool reachable = await dbContext.Database.CanConnectAsync(cancellationToken);
            stopwatch.Stop();

            return reachable
                ? HealthCheckResult.Healthy($"Database reachable in {stopwatch.ElapsedMilliseconds} ms")
                : HealthCheckResult.Unhealthy("Database is not reachable");
        }
        catch (Exception exception)
        {
            stopwatch.Stop();

            return HealthCheckResult.Unhealthy(
                $"Database check failed after {stopwatch.ElapsedMilliseconds} ms",
                exception);
        }
    }
}
