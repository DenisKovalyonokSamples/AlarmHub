using Microsoft.Extensions.Options;
namespace AlarmHub.Processing.Infrastructure.Retention;

/// <summary>
/// Runs the retention sweep on a timer.
/// </summary>
/// <remarks>
/// The first sweep runs shortly after startup, so a deployment that was down for a week catches up
/// immediately; afterwards it runs once per configured interval.
/// </remarks>
public sealed partial class IncidentRetentionMonitor(
    IServiceScopeFactory scopeFactory,
    IOptions<RetentionOptions> options,
    ILogger<IncidentRetentionMonitor> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        RetentionOptions settings = options.Value;

        if (!settings.Enabled)
        {
            return;
        }

        TimeSpan interval = TimeSpan.FromHours(Math.Max(1, settings.SweepIntervalHours));
        using PeriodicTimer timer = new(interval);

        do
        {
            try
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                IncidentRetentionSweeper sweeper = scope.ServiceProvider.GetRequiredService<IncidentRetentionSweeper>();

                await sweeper.SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A failed sweep must not stop the timer: tomorrow's attempt is the retry.
                LogSweepFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(EventId = 2102, Level = LogLevel.Warning,
        Message = "Retention sweep failed; the next attempt is scheduled")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}

