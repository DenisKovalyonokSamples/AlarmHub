using System.Net.Http.Json;
using AlarmHub.Contracts.Incidents;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The incident list can be narrowed to a set of sites, which is what the customer portal relies on to
/// show only its own history.
/// </summary>
public sealed class IncidentSiteFilterTests(ProcessingFactory factory) : IClassFixture<ProcessingFactory>
{
    /// <summary>Only incidents of the requested sites are returned.</summary>
    [Fact]
    public async Task List_WithSiteFilter_ReturnsOnlyThoseSites()
    {
        await factory.ResetAsync();

        Guid ownSite = Guid.NewGuid();
        Guid otherSite = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await factory.SeedIncidentAsync(IncidentSeverity.Alarm, now.AddMinutes(-10), siteId: ownSite);
        await factory.SeedIncidentAsync(IncidentSeverity.Warning, now.AddMinutes(-20), siteId: ownSite);
        await factory.SeedIncidentAsync(IncidentSeverity.Alarm, now.AddMinutes(-30), siteId: otherSite);

        HttpClient client = factory.CreateClient();

        IncidentPayload[]? incidents = await client.GetFromJsonAsync<IncidentPayload[]>(
            $"/api/incidents?siteIds={ownSite}&take=50");

        Assert.NotNull(incidents);
        Assert.Equal(2, incidents!.Length);
        Assert.All(incidents, incident => Assert.Equal(ownSite, incident.SiteId));
    }

    /// <summary>Without the filter the whole queue is returned, which the console relies on.</summary>
    [Fact]
    public async Task List_WithoutFilter_ReturnsEverything()
    {
        await factory.ResetAsync();

        DateTimeOffset now = DateTimeOffset.UtcNow;
        await factory.SeedIncidentAsync(IncidentSeverity.Alarm, now.AddMinutes(-5));
        await factory.SeedIncidentAsync(IncidentSeverity.Warning, now.AddMinutes(-15));

        HttpClient client = factory.CreateClient();

        IncidentPayload[]? incidents = await client.GetFromJsonAsync<IncidentPayload[]>("/api/incidents?take=50");

        Assert.Equal(2, incidents!.Length);
    }

    private sealed record IncidentPayload(
        Guid Id,
        Guid SiteId,
        Guid PanelId,
        Guid TriggerEventId,
        string Severity,
        string Status,
        string Title,
        DateTimeOffset OpenedAt);
}
