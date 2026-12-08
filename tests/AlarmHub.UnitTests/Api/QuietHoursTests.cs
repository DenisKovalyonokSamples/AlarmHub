using AlarmHub.Api.Domain.Sites;

namespace AlarmHub.UnitTests.Api;

/// <summary>
/// Quiet hours decide when a customer may be woken: only alarm-severity incidents reach the contacts
/// inside the window, everything else waits for the inbox.
/// </summary>
/// <remarks>
/// The overnight case is the one that breaks naive implementations (23:00 to 07:00 is two ranges, not
/// one invalid one), and the boundary matters: a call at exactly 07:00 is already allowed.
/// </remarks>
public sealed class QuietHoursTests
{
    /// <summary>A daytime window contains the times inside it and nothing else.</summary>
    [Fact]
    public void DaytimeWindow_ContainsOnlyItsHours()
    {
        QuietHours quietHours = QuietHours.Create(new TimeOnly(13, 0), new TimeOnly(15, 0));

        Assert.True(quietHours.Contains(new TimeOnly(13, 30)));
        Assert.True(quietHours.Contains(new TimeOnly(14, 59)));
        Assert.False(quietHours.Contains(new TimeOnly(12, 59)));
        Assert.False(quietHours.Contains(new TimeOnly(15, 0)));
    }

    /// <summary>An overnight window wraps around midnight.</summary>
    [Fact]
    public void OvernightWindow_WrapsAroundMidnight()
    {
        QuietHours quietHours = QuietHours.Create(new TimeOnly(23, 0), new TimeOnly(7, 0));

        Assert.True(quietHours.Contains(new TimeOnly(23, 30)));
        Assert.True(quietHours.Contains(new TimeOnly(0, 30)));
        Assert.True(quietHours.Contains(new TimeOnly(6, 59)));
        Assert.False(quietHours.Contains(new TimeOnly(7, 0)));
        Assert.False(quietHours.Contains(new TimeOnly(12, 0)));
    }

    /// <summary>The start is inside the window, the end is not: calls resume at the end.</summary>
    [Fact]
    public void WindowStart_IsInclusive_EndExclusive()
    {
        QuietHours quietHours = QuietHours.Create(new TimeOnly(22, 0), new TimeOnly(6, 0));

        Assert.True(quietHours.Contains(new TimeOnly(22, 0)));
        Assert.False(quietHours.Contains(new TimeOnly(6, 0)));
    }

    /// <summary>A zero-length window is a mistake, not "quiet all day".</summary>
    [Fact]
    public void EmptyWindow_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => QuietHours.Create(new TimeOnly(8, 0), new TimeOnly(8, 0)));
    }
}
