using AlarmHub.Contracts.Incidents;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The service-level export: the same thirty-day window as the JSON endpoint, one row per severity.
/// </summary>
/// <remarks>
/// The test asserts the header and one real row, not the whole formatting: a spreadsheet cares that
/// the columns are stable, and the numbers are already covered by the metrics tests.
/// </remarks>
public sealed class IncidentMetricsExportTests(ProcessingFactory factory) : IClassFixture<ProcessingFactory>
{
    /// <summary>The export returns CSV with a header and a row per severity.</summary>
    [Fact]
    public async Task Export_ReturnsCsvPerSeverity()
    {
        await factory.ResetAsync();

        DateTimeOffset now = DateTimeOffset.UtcNow;

        await factory.SeedIncidentAsync(
            IncidentSeverity.Alarm,
            now.AddDays(-2),
            acknowledgedAfter: TimeSpan.FromMinutes(4),
            closedAfter: TimeSpan.FromMinutes(20));

        await factory.SeedIncidentAsync(
            IncidentSeverity.Warning,
            now.AddDays(-1),
            acknowledgedAfter: TimeSpan.FromMinutes(10),
            closedAfter: TimeSpan.FromMinutes(40));

        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/incidents/metrics/export");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);

        string body = await response.Content.ReadAsStringAsync();
        string[] lines = body.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.StartsWith("severity,opened,acknowledged,closed", lines[0], StringComparison.Ordinal);
        Assert.Contains(lines, line => line.StartsWith("Alarm,", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Warning,", StringComparison.Ordinal));
    }
}
