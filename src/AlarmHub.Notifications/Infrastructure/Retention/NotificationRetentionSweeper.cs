using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Notifications.Infrastructure.Retention;

/// <summary>
/// Retention settings for the delivery history.
/// </summary>
/// <remarks>
/// Sent notifications are evidence for support, but they are also the fastest growing table in this
/// service. Failed and pending rows are never removed by the sweep: they are a bug to look at.
/// </remarks>
public sealed class NotificationRetentionOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Retention";

    /// <summary>Days a sent notification is kept.</summary>
    public int SentRetentionDays { get; set; } = 90;

    /// <summary>Hours between sweeps.</summary>
    public int SweepIntervalHours { get; set; } = 24;

    /// <summary>Set to false to keep everything (development databases).</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Deletes sent notifications that fell out of the retention window.</summary>
public sealed partial class NotificationRetentionSweeper(
    NotificationsDbContext dbContext,
    TimeProvider timeProvider,
    IOptions<NotificationRetentionOptions> options,
    ILogger<NotificationRetentionSweeper> logger)
{
    /// <summary>Removes the expired rows and returns how many were deleted.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        NotificationRetentionOptions settings = options.Value;

        if (!settings.Enabled)
        {
            return 0;
        }

        DateTimeOffset cutoff = timeProvider.GetUtcNow().AddDays(-settings.SentRetentionDays);

        int deleted = await dbContext.Notifications
            .Where(record => record.Status == Domain.NotificationStatus.Sent
                && record.SentAt != null
                && record.SentAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        if (deleted > 0)
        {
            LogRetentionSweep(logger, deleted, cutoff);
        }

        return deleted;
    }

    [LoggerMessage(EventId = 5101, Level = LogLevel.Information,
        Message = "Retention sweep removed {Count} sent notifications older than {Cutoff}")]
    private static partial void LogRetentionSweep(ILogger logger, int count, DateTimeOffset cutoff);
}

