namespace AlarmHub.IntegrationTests;

/// <summary>
/// Ingest service with a deliberately tiny rate limit, so the throttling test does not have to send a
/// hundred events.
/// </summary>
/// <remarks>
/// A separate factory keeps the other ingest tests on realistic limits: sharing one factory meant a
/// test that sends many events could exhaust the window of an unrelated test.
/// </remarks>
public sealed class ThrottledIngestFactory : IngestFactory
{
    /// <summary>Events one panel may send within the window in these tests.</summary>
    public const int PermitLimit = 3;

    /// <inheritdoc />
    protected override void ApplyExtraSettings(Dictionary<string, string?> settings)
    {
        settings["RateLimit:PermitLimit"] = PermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        settings["RateLimit:WindowSeconds"] = "60";
    }
}
