using System.Diagnostics.Metrics;

namespace AlarmHub.Processing.Infrastructure;

/// <summary>
/// Business metrics for the incident pipeline.
/// </summary>
/// <remarks>
/// A trace answers "what happened to this alarm"; a counter answers "is the platform behaving".
/// The dashboard and the alerts in <c>deploy/azure</c> read these, so they are named after the
/// business event, not after the endpoint.
/// </remarks>
public static class ProcessingMetrics
{
    /// <summary>Meter exported through OpenTelemetry and the Prometheus endpoint.</summary>
    public const string MeterName = "AlarmHub.Processing";

    private static readonly Counter<long> IncidentsOpenedCounter = new Meter(MeterName).CreateCounter<long>(
        "incidents_opened",
        unit: "{incident}",
        description: "Incidents opened by the rules engine, tagged with severity.");

    /// <summary>Counts one opened incident.</summary>
    /// <param name="severity">Severity assigned by the rules engine.</param>
    public static void IncidentOpened(string severity) =>
        IncidentsOpenedCounter.Add(1, new KeyValuePair<string, object?>("severity", severity));
}
