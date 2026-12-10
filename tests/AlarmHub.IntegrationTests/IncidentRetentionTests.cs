using AlarmHub.Contracts.Incidents;
using AlarmHub.Processing.Domain;
using AlarmHub.Processing.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Incident retention: closed history expires, open work never does.
/// </summary>
/// <remarks>
/// The sweep is a scoped class, so the test calls it directly instead of waiting for the timer; the
/// hosted service only owns the schedule.
/// </remarks>
public sealed class IncidentRetentionTests(ProcessingFactory factory) : IClassFixture<ProcessingFactory>
{
    /// <summary>Only the closed incident outside the window is removed.</summary>
    [Fact]
    public async Task Sweep_RemovesOnlyExpiredClosedIncidents()
    {
        await factory.ResetAsync();

        DateTimeOffset now = DateTimeOffset.UtcNow;

        // 400 days old and closed the same day: expired.
        await factory.SeedIncidentAsync(
            IncidentSeverity.Alarm,
            now.AddDays(-400),
            acknowledgedAfter: TimeSpan.FromMinutes(5),
            closedAfter: TimeSpan.FromMinutes(45));

        // Recent history stays.
        await factory.SeedIncidentAsync(
            IncidentSeverity.Warning,
            now.AddDays(-10),
            acknowledgedAfter: TimeSpan.FromMinutes(5),
            closedAfter: TimeSpan.FromMinutes(30));

        // Old but still open: it is somebody's work, not history.
        await factory.SeedIncidentAsync(IncidentSeverity.Alarm, now.AddDays(-400));

        using IServiceScope scope = factory.Services.CreateScope();
        IncidentRetentionSweeper sweeper = scope.ServiceProvider.GetRequiredService<IncidentRetentionSweeper>();

        int deleted = await sweeper.SweepAsync(CancellationToken.None);

        Assert.Equal(1, deleted);

        await factory.WithDbContextAsync(async dbContext =>
        {
            List<Incident> remaining = await dbContext.Incidents.AsNoTracking().ToListAsync();

            Assert.Equal(2, remaining.Count);
            Assert.Contains(remaining, incident => incident.Status == IncidentStatus.Open);
            Assert.Contains(remaining, incident => incident.ClosedAt > now.AddDays(-30));
        });
    }
}
