using AlarmHub.Api.Domain.Panels;

namespace AlarmHub.Api.Infrastructure.Panels;

/// <summary>
/// Source-generated log messages for the panel liveness monitor.
/// </summary>
/// <remarks>
/// <c>LoggerMessage</c> delegates are required by CA1848 and keep the sweep allocation-free when the
/// level is disabled.
/// </remarks>
internal static partial class PanelsLog
{
    /// <summary>A panel stopped reporting.</summary>
    /// <param name="logger">Logger.</param>
    /// <param name="panelId">Panel identifier.</param>
    /// <param name="serialNumber">Manufacturer serial number.</param>
    /// <param name="lastSeenAt">Moment of the last heartbeat.</param>
    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning,
        Message = "Panel {SerialNumber} ({PanelId}) went offline; last seen {LastSeenAt:o}")]
    public static partial void PanelWentOffline(ILogger logger, Guid panelId, string serialNumber, DateTimeOffset? lastSeenAt);

    /// <summary>A sweep changed the state of several panels.</summary>
    /// <param name="logger">Logger.</param>
    /// <param name="count">Number of panels marked offline.</param>
    [LoggerMessage(EventId = 2002, Level = LogLevel.Information,
        Message = "Marked {Count} panel(s) offline")]
    public static partial void SweepCompleted(ILogger logger, int count);

    /// <summary>A sweep failed; the loop retries on the next tick.</summary>
    /// <param name="logger">Logger.</param>
    /// <param name="exception">Failure.</param>
    [LoggerMessage(EventId = 2003, Level = LogLevel.Error,
        Message = "Panel liveness sweep failed; retrying on the next tick")]
    public static partial void SweepFailed(ILogger logger, Exception exception);
}
