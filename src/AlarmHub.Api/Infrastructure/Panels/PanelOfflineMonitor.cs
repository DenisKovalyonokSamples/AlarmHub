using AlarmHub.Api.Infrastructure.Panels;
using Microsoft.Extensions.Options;

namespace AlarmHub.Api.Infrastructure.Panels;

/// <summary>
/// Runs <see cref="PanelOfflineSweeper"/> on a timer for the lifetime of the service.
/// </summary>
/// <remarks>
/// A failure inside one sweep is logged and the loop continues: a transient database error must not
/// stop the monitor until the next deployment.
/// </remarks>
/// <param name="scopeFactory">Scope factory; the sweeper needs a scoped DbContext.</param>
/// <param name="options">Liveness thresholds.</param>
/// <param name="logger">Logger.</param>
public sealed class PanelOfflineMonitor(
    IServiceScopeFactory scopeFactory,
    IOptions<PanelLivenessOptions> options,
    ILogger<PanelOfflineMonitor> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        TimeSpan interval = TimeSpan.FromSeconds(Math.Max(5, options.Value.SweepIntervalSeconds));

        using PeriodicTimer timer = new(interval, TimeProvider.System);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                PanelOfflineSweeper sweeper = scope.ServiceProvider.GetRequiredService<PanelOfflineSweeper>();
                int changed = await sweeper.SweepAsync(stoppingToken);

                if (changed > 0)
                {
                    PanelsLog.SweepCompleted(logger, changed);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                PanelsLog.SweepFailed(logger, exception);
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
