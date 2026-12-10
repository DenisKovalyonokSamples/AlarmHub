using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Processing.Infrastructure.Retention;

/// <summary>
/// Retention settings for incidents.
/// </summary>
/// <remarks>
/// An alarm company keeps incident history because customers ask "what happened in March", but the
/// table must not grow forever: closed incidents older than the retention window are removed by a
/// daily sweep. Open incidents are never touched, however old they are вЂ” they are somebody's work.
/// </remarks>
public sealed class RetentionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Retention";

    /// <summary>Days a closed incident is kept.</summary>
    public int IncidentRetentionDays { get; set; } = 365;

    /// <summary>Hours between sweeps.</summary>
    public int SweepIntervalHours { get; set; } = 24;

    /// <summary>Set to false to keep everything (development databases).</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Deletes closed incidents that fell out of the retention window.
/// </summary>
/// <remarks>
/// The sweep is a plain scoped class rather than a background service so a test can call it with a
/// clock of its choosing; the hosted service only worries about the schedule.
/// </remarks>
public sealed partial class IncidentRetentionSweeper(
    ProcessingDbContext dbContext,
    TimeProvider timeProvider,
    IOptions<RetentionOptions> options,
    ILogger<IncidentRetentionSweeper> logger)
{
    /// <summary>Removes the expired incidents and returns how many rows were deleted.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        RetentionOptions settings = options.Value;

        if (!settings.Enabled)
        {
            return 0;
        }

        DateTimeOffset cutoff = timeProvider.GetUtcNow().AddDays(-settings.IncidentRetentionDays);

        // Only closed incidents expire: an open one is still work, no matter how old it is.
        int deleted = await dbContext.Incidents
            .Where(incident => incident.Status == Domain.IncidentStatus.Closed
                && incident.ClosedAt != null
                && incident.ClosedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted > 0)
        {
            LogRetentionSweep(logger, deleted, cutoff);
        }

        return deleted;
    }

    [LoggerMessage(EventId = 2101, Level = LogLevel.Information,
        Message = "Retention sweep removed {Count} closed incidents older than {Cutoff}")]
    private static partial void LogRetentionSweep(ILogger logger, int count, DateTimeOffset cutoff);
}

