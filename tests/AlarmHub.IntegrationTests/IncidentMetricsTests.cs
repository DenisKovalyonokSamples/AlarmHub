using System.Net.Http.Json;
using AlarmHub.Contracts.Incidents;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The operations overview endpoint: counts, reaction times and service-level breaches.
/// </summary>
public sealed class IncidentMetricsTests(ProcessingFactory factory) : IClassFixture<ProcessingFactory>
{
    /// <summary>An empty queue reports zeroes and no averages instead of NaN.</summary>
    [Fact]
    public async Task EmptyQueue_ReturnsZeroesAndNoAverages()
    {
        await factory.ResetAsync();
        HttpClient client = factory.CreateClient();

        MetricsPayload metrics = (await client.GetFromJsonAsync<MetricsPayload>("/api/incidents/metrics"))!;

        Assert.Equal(0, metrics.Total);
        Assert.Null(metrics.AverageAcknowledgeMinutes);
        Assert.Null(metrics.OldestOpenMinutes);
    }

    /// <summary>Counts, averages and the 30-minute breach are computed from the stored lifecycle.</summary>
    [Fact]
    public async Task MixedQueue_ReturnsCountsAveragesAndBreach()
    {
        await factory.ResetAsync();

        DateTimeOffset now = DateTimeOffset.UtcNow;

        // Open for two hours: a service-level breach for a monitoring centre.
        await factory.SeedIncidentAsync(IncidentSeverity.Alarm, now.AddMinutes(-120));

        // Acknowledged after 10 minutes, still open.
        await factory.SeedIncidentAsync(IncidentSeverity.Warning, now.AddMinutes(-40), acknowledgedAfter: TimeSpan.FromMinutes(10));

        // Acknowledged after 5 minutes and closed 25 minutes after opening.
        await factory.SeedIncidentAsync(
            IncidentSeverity.Alarm,
            now.AddMinutes(-90),
            acknowledgedAfter: TimeSpan.FromMinutes(5),
            closedAfter: TimeSpan.FromMinutes(25));

        HttpClient client = factory.CreateClient();

        MetricsPayload metrics = (await client.GetFromJsonAsync<MetricsPayload>("/api/incidents/metrics"))!;

        Assert.Equal(3, metrics.Total);
        Assert.Equal(1, metrics.Open);
        Assert.Equal(1, metrics.Acknowledged);
        Assert.Equal(1, metrics.Closed);
        Assert.Equal(1, metrics.BreachedOpen);
        Assert.Equal(7.5, metrics.AverageAcknowledgeMinutes);
        Assert.Equal(25, metrics.AverageCloseMinutes);
        Assert.True(metrics.OldestOpenMinutes >= 110);

        SeverityCountPayload alarm = Assert.Single(metrics.BySeverity, item => item.Severity == "Alarm");
        Assert.Equal(2, alarm.Count);
    }

    private sealed record MetricsPayload(
        int Total,
        int Open,
        int Acknowledged,
        int Closed,
        int BreachedOpen,
        double? AverageAcknowledgeMinutes,
        double? AverageCloseMinutes,
        double? OldestOpenMinutes,
        IReadOnlyList<SeverityCountPayload> BySeverity);

    private sealed record SeverityCountPayload(string Severity, int Count);
}
