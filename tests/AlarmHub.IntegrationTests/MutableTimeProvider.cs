namespace AlarmHub.IntegrationTests;

/// <summary>
/// Clock the tests can move forward, so time-dependent behaviour (a panel going silent, a service
/// level breach) is asserted without waiting or sleeping.
/// </summary>
public sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => _now;

    /// <summary>Moves the clock forward.</summary>
    /// <param name="delta">How far to advance.</param>
    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}
