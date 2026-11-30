// A panel that stops calling is the most dangerous failure in an alarm business: the site looks
// protected on paper and nobody reacts until the customer notices. This sweeper turns "last seen a
// long time ago" into an Offline status the console shows and the monitoring centre can chase.
namespace AlarmHub.Api.Infrastructure.Panels;

/// <summary>Configuration for panel liveness.</summary>
public sealed class PanelLivenessOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Panels";

    /// <summary>
    /// How long a panel may stay silent before it is considered offline. Defaults to 15 minutes.
    /// </summary>
    public int OfflineAfterMinutes { get; set; } = 15;

    /// <summary>How often the sweeper runs. Defaults to one minute.</summary>
    public int SweepIntervalSeconds { get; set; } = 60;
}
