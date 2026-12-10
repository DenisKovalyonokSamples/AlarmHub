using Microsoft.Extensions.Options;
namespace AlarmHub.Notifications.Infrastructure.Retention;

/// <summary>Runs the notification retention sweep on a timer.</summary>
public sealed partial class NotificationRetentionMonitor(
    IServiceScopeFactory scopeFactory,
    IOptions<NotificationRetentionOptions> options,
    ILogger<NotificationRetentionMonitor> logger)
    : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        NotificationRetentionOptions settings = options.Value;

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
                NotificationRetentionSweeper sweeper =
                    scope.ServiceProvider.GetRequiredService<NotificationRetentionSweeper>();

                await sweeper.SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                LogSweepFailed(logger, exception);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(EventId = 5102, Level = LogLevel.Warning,
        Message = "Notification retention sweep failed; the next attempt is scheduled")]
    private static partial void LogSweepFailed(ILogger logger, Exception exception);
}

