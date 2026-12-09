using System.Diagnostics.Metrics;
using AlarmHub.Notifications.Infrastructure;

namespace AlarmHub.UnitTests.Notifications;

/// <summary>
/// Business counters are part of the contract with the dashboard: if a counter silently stops
/// emitting, the alert that watches it stops working too.
/// </summary>
/// <remarks>
/// A MeterListener captures the measurements without an exporter, so the test stays fast and does not
/// depend on the collector being up.
/// </remarks>
public sealed class NotificationsMetricsTests
{
    /// <summary>The sent counter reports one measurement per delivery.</summary>
    [Fact]
    public void NotificationSent_EmitsOneMeasurement()
    {
        using MeterListener listener = new();
        long total = 0;

        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == NotificationsMetrics.MeterName && instrument.Name == "notifications_sent")
            {
                source.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref total, measurement));
        listener.Start();

        NotificationsMetrics.NotificationSent();
        NotificationsMetrics.NotificationSent();

        Assert.Equal(2, total);
    }

    /// <summary>The deferral counter is separate: quiet hours must not look like a delivery.</summary>
    [Fact]
    public void QuietHoursDeferred_EmitsOnItsOwnCounter()
    {
        using MeterListener listener = new();
        long deferred = 0;

        listener.InstrumentPublished = (instrument, source) =>
        {
            if (instrument.Meter.Name == NotificationsMetrics.MeterName && instrument.Name == "notifications_deferred")
            {
                source.EnableMeasurementEvents(instrument);
            }
        };

        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref deferred, measurement));
        listener.Start();

        NotificationsMetrics.QuietHoursDeferred();

        Assert.Equal(1, deferred);
    }
}
