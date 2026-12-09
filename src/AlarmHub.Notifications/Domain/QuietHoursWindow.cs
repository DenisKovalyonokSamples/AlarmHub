namespace AlarmHub.Notifications.Domain;

/// <summary>
/// A quiet-hours window expressed as times of day, in the site's own time zone.
/// </summary>
/// <param name="Start">Window start.</param>
/// <param name="End">Window end; may be earlier than the start, meaning the window crosses midnight.</param>
public sealed record QuietHoursWindow(TimeOnly Start, TimeOnly End)
{
    /// <summary>Returns true when the supplied local time falls inside the window.</summary>
    /// <param name="localTime">Time of day in the site's time zone.</param>
    public bool Contains(TimeOnly localTime) =>
        Start < End
            ? localTime >= Start && localTime < End
            : localTime >= Start || localTime < End;
}
