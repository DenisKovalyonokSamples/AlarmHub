using AlarmHub.Contracts.Incidents;

namespace AlarmHub.Notifications.Domain;

/// <summary>
/// Decides who may be woken when an incident opens.
/// </summary>
/// <remarks>
/// The rule is deliberately small and pure: inside a site's quiet hours only alarm-severity incidents
/// reach the customer's contacts, everything else waits for the operations inbox. Keeping it free of
/// infrastructure is what makes the boundary cases (23:00 to 07:00, exactly 07:00) testable without a
/// clock or a database.
/// </remarks>
public static class NotificationPolicy
{
    /// <summary>Returns true when the customer's contacts may be woken for this incident.</summary>
    /// <param name="severity">Severity of the incident.</param>
    /// <param name="localTime">Current time of day in the site's time zone.</param>
    /// <param name="quietHours">Configured window, or null when the site is always awake.</param>
    public static bool MayWakeContacts(IncidentSeverity severity, TimeOnly localTime, QuietHoursWindow? quietHours)
    {
        if (quietHours is null || !quietHours.Contains(localTime))
        {
            return true;
        }

        // Inside the window only a real alarm justifies a phone call.
        return IsAlarm(severity);
    }

    /// <summary>True when the severity is the one that may interrupt the customer.</summary>
    /// <param name="severity">Severity of the incident.</param>
    public static bool IsAlarm(IncidentSeverity severity) =>
        severity is IncidentSeverity.Alarm or IncidentSeverity.Critical;
}
