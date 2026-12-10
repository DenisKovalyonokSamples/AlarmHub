namespace AlarmHub.IntegrationTests;

/// <summary>
/// API with a deliberately tiny rate limit, so the throttling test does not need three hundred calls.
/// </summary>
/// <remarks>
/// A separate factory keeps every other API test on realistic limits: sharing one factory meant a test
/// that sends a burst could exhaust the window of an unrelated test.
/// </remarks>
public sealed class RateLimitedApiFactory : ApiFactory
{
    /// <summary>Requests one client may send within the window in these tests.</summary>
    public const int PermitLimit = 3;

    /// <inheritdoc />
    protected override void ApplyExtraSettings(Dictionary<string, string?> settings)
    {
        settings["RateLimit:PermitLimit"] = PermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        settings["RateLimit:WindowSeconds"] = "60";
    }
}
