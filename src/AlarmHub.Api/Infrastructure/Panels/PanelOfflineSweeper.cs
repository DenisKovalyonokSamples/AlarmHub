using AlarmHub.Api.Domain.Panels;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AlarmHub.Api.Infrastructure.Panels;

/// <summary>
/// Marks silent panels as offline.
/// </summary>
/// <remarks>
/// The sweep is a separate class rather than code inside the hosted service so a test can run it once
/// with the real database and assert the transition, without waiting for a timer.
/// </remarks>
/// <param name="dbContext">API database.</param>
/// <param name="timeProvider">Clock.</param>
/// <param name="options">Liveness thresholds.</param>
/// <param name="logger">Logger.</param>
public sealed class PanelOfflineSweeper(
    AlarmHubDbContext dbContext,
    TimeProvider timeProvider,
    IOptions<PanelLivenessOptions> options,
    ILogger<PanelOfflineSweeper> logger)
{
    /// <summary>
    /// Flips every panel whose last heartbeat is older than the configured threshold to offline.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of panels that changed state.</returns>
    public async Task<int> SweepAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset threshold = now.AddMinutes(-options.Value.OfflineAfterMinutes);

        // Only panels that reported at least once can go offline: a freshly registered panel is
        // Unknown until it calls, and "never seen" is a different conversation with the customer.
        List<AlarmPanel> silent = await dbContext.Panels
            .Where(panel => panel.Status == PanelStatus.Online && panel.LastSeenAt != null && panel.LastSeenAt < threshold)
            .ToListAsync(cancellationToken);

        if (silent.Count == 0)
        {
            return 0;
        }

        foreach (AlarmPanel panel in silent)
        {
            panel.MarkOffline(now);
            PanelsLog.PanelWentOffline(logger, panel.Id, panel.SerialNumber, panel.LastSeenAt);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return silent.Count;
    }
}
