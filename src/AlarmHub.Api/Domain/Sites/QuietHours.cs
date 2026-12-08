namespace AlarmHub.Api.Domain.Sites;

/// <summary>
/// The window during which only serious alarms may wake the site's contacts.
/// </summary>
/// <remarks>
/// An alarm company that calls a customer for every tamper at 03:00 loses the customer; one that
/// stays silent during a real break-in loses the house. Quiet hours draw that line explicitly, in the
/// site's own time zone, and the notification service evaluates them when an incident opens.
/// </remarks>
public sealed record QuietHours
{
    /// <summary>Start of the quiet window, local to the site.</summary>
    public TimeOnly Start { get; private init; }

    /// <summary>End of the quiet window, local to the site. May be earlier than <see cref="Start"/>, meaning overnight.</summary>
    public TimeOnly End { get; private init; }

    /// <summary>Creates a quiet-hours window.</summary>
    /// <param name="start">Window start.</param>
    /// <param name="end">Window end; must differ from the start.</param>
    /// <exception cref="ArgumentException">Thrown when the window is empty.</exception>
    public static QuietHours Create(TimeOnly start, TimeOnly end)
    {
        if (start == end)
        {
            throw new ArgumentException("A quiet window must have a length.", nameof(end));
        }

        return new QuietHours { Start = start, End = end };
    }

    /// <summary>Returns true when the supplied local time falls inside the window.</summary>
    /// <param name="localTime">Time of day in the site's time zone.</param>
    public bool Contains(TimeOnly localTime)
    {
        // The window may cross midnight: 23:00 to 07:00 is two ranges, not one invalid one.
        return Start < End
            ? localTime >= Start && localTime < End
            : localTime >= Start || localTime < End;
    }
}
