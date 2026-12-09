using AlarmHub.Contracts.Incidents;
using AlarmHub.Notifications.Domain;

namespace AlarmHub.UnitTests.Notifications;

/// <summary>
/// Quiet hours decide who is woken: inside the window only an alarm may reach the customer.
/// </summary>
/// <remarks>
/// This is the rule that separates "the alarm company called me at 03:00 for a tamper" from "nobody
/// called me during the break-in", so every branch is pinned: awake site, quiet warning, quiet alarm.
/// </remarks>
public sealed class NotificationPolicyTests
{
    private static readonly QuietHoursWindow Night = new(new TimeOnly(23, 0), new TimeOnly(7, 0));

    /// <summary>Outside the window every severity reaches the contacts.</summary>
    [Fact]
    public void OutsideQuietHours_WarningStillWakes()
    {
        Assert.True(NotificationPolicy.MayWakeContacts(IncidentSeverity.Warning, new TimeOnly(12, 0), Night));
    }

    /// <summary>Inside the window a warning waits for the morning.</summary>
    [Fact]
    public void InsideQuietHours_WarningIsDeferred()
    {
        Assert.False(NotificationPolicy.MayWakeContacts(IncidentSeverity.Warning, new TimeOnly(3, 0), Night));
    }

    /// <summary>Inside the window a real alarm still wakes the customer.</summary>
    [Fact]
    public void InsideQuietHours_AlarmStillWakes()
    {
        Assert.True(NotificationPolicy.MayWakeContacts(IncidentSeverity.Alarm, new TimeOnly(3, 0), Night));
    }

    /// <summary>A site without a window is always awake.</summary>
    [Fact]
    public void SiteWithoutWindow_AlwaysWakes()
    {
        Assert.True(NotificationPolicy.MayWakeContacts(IncidentSeverity.Warning, new TimeOnly(3, 0), null));
    }

    /// <summary>At the end of the window calls resume: 07:00 is already morning.</summary>
    [Fact]
    public void WindowEnd_IsAlreadyAwake()
    {
        Assert.True(NotificationPolicy.MayWakeContacts(IncidentSeverity.Warning, new TimeOnly(7, 0), Night));
    }
}
