using System.Diagnostics.Metrics;

namespace AlarmHub.Notifications.Infrastructure;

/// <summary>
/// Business metrics for the delivery pipeline.
/// </summary>
/// <remarks>
/// `notifications_sent` against `notifications_deferred` tells the operator whether quiet hours are
/// swallowing alerts: a rising deferral ratio with a flat send ratio is a product decision, a rising
/// failure ratio is an incident.
/// </remarks>
public static class NotificationsMetrics
{
    /// <summary>Meter exported through OpenTelemetry and the Prometheus endpoint.</summary>
    public const string MeterName = "AlarmHub.Notifications";

    private static readonly Counter<long> SentCounter = new Meter(MeterName).CreateCounter<long>(
        "notifications_sent",
        unit: "{notification}",
        description: "Notifications handed to the provider.");

    private static readonly Counter<long> DeferredCounter = new Meter(MeterName).CreateCounter<long>(
        "notifications_deferred",
        unit: "{notification}",
        description: "Incidents diverted to the operations inbox because of quiet hours.");

    /// <summary>Counts one delivered notification.</summary>
    public static void NotificationSent() => SentCounter.Add(1);

    /// <summary>Counts one incident deferred by quiet hours.</summary>
    public static void QuietHoursDeferred() => DeferredCounter.Add(1);
}
