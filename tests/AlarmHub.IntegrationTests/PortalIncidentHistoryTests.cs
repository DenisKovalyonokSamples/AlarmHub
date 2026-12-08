using System.Net.Http.Json;
using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Sites;
using AlarmHub.Api.Infrastructure.Incidents;
using Microsoft.Extensions.DependencyInjection;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Portal incident history: the API resolves the customer's sites and asks processing only for those,
/// and a customer can only open the timeline of an incident at their own site.
/// </summary>
/// <remarks>
/// The incident service is replaced by a stub so the test stays focused on the authorization boundary;
/// the real HTTP hop is covered by the processing tests.
/// </remarks>
public sealed class PortalIncidentHistoryTests(PortalFactory factory) : IClassFixture<PortalFactory>
{
    /// <summary>The portal asks processing for the sites of its own customer only.</summary>
    [Fact]
    public async Task Portal_Incidents_AreRequestedForOwnSitesOnly()
    {
        HttpClient client = factory.CreateClient();

        Guid ownSite = await SeedCustomerAsync(factory.Email, "Calle Historia 1");
        Guid otherSite = await SeedCustomerAsync($"other+{Guid.NewGuid():N}@alarmhub.test", "Calle Historia 2");

        PortalIncidentPayload[]? incidents = await client.GetFromJsonAsync<PortalIncidentPayload[]>("/portal/incidents");

        Assert.NotNull(incidents);

        StubIncidentDirectory stub = Stub();
        IReadOnlyCollection<Guid> requested = Assert.Single(stub.RequestedSiteIds);

        Assert.Contains(ownSite, requested);
        Assert.DoesNotContain(otherSite, requested);
    }

    /// <summary>The timeline of an incident at the customer's own site is returned.</summary>
    [Fact]
    public async Task Portal_Timeline_IsReturnedForOwnIncident()
    {
        HttpClient client = factory.CreateClient();
        Guid ownSite = await SeedCustomerAsync(factory.Email, "Calle Historia 3");
        Guid incidentId = Guid.NewGuid();

        Stub().AddIncident(incidentId, ownSite, withTimeline: true);

        TimelinePayload[]? timeline = await client.GetFromJsonAsync<TimelinePayload[]>(
            $"/portal/incidents/{incidentId}/timeline");

        Assert.NotNull(timeline);
        Assert.Equal(2, timeline!.Length);
        Assert.Equal("opened", timeline[0].Kind);
    }

    /// <summary>An incident at another customer's site is indistinguishable from a missing one.</summary>
    [Fact]
    public async Task Portal_Timeline_HidesForeignIncidents()
    {
        HttpClient client = factory.CreateClient();
        await SeedCustomerAsync(factory.Email, "Calle Historia 4");
        Guid foreignSite = await SeedCustomerAsync($"foreign+{Guid.NewGuid():N}@alarmhub.test", "Calle Historia 5");
        Guid incidentId = Guid.NewGuid();

        Stub().AddIncident(incidentId, foreignSite, withTimeline: true);

        HttpResponseMessage response = await client.GetAsync($"/portal/incidents/{incidentId}/timeline");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    private StubIncidentDirectory Stub() =>
        (StubIncidentDirectory)factory.Services.GetRequiredService<IIncidentDirectory>();

    /// <summary>Creates a customer with one site and returns the site id.</summary>
    private async Task<Guid> SeedCustomerAsync(string email, string street)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid siteId = Guid.Empty;

        await factory.WithDbContextAsync(async dbContext =>
        {
            Customer? existing = dbContext.Customers.SingleOrDefault(candidate => candidate.Email == email);
            Customer customer = existing ?? Customer.Create($"Portal {email}", email, now);

            Site site = Site.Create(
                customer.Id,
                $"Site {street}",
                new Address(street, "Malaga", "29005", "ES"),
                "Europe/Madrid",
                now);

            siteId = site.Id;

            if (existing is null)
            {
                dbContext.Customers.Add(customer);
            }

            dbContext.Sites.Add(site);
            await dbContext.SaveChangesAsync();
        });

        return siteId;
    }

    private sealed record PortalIncidentPayload(Guid Id, Guid SiteId, string Severity, string Status);

    private sealed record TimelinePayload(DateTimeOffset At, string Kind, string Description);
}

/// <summary>Recording stub registered by <see cref="PortalFactory"/>.</summary>
public sealed class StubIncidentDirectory : IIncidentDirectory
{
    private readonly Dictionary<Guid, IncidentSummary> _incidents = [];
    private readonly Dictionary<Guid, IReadOnlyCollection<IncidentTimelineEntry>> _timelines = [];

    /// <summary>Site id lists the API requested, in call order.</summary>
    public List<IReadOnlyCollection<Guid>> RequestedSiteIds { get; } = [];

    /// <summary>Registers an incident the stub will answer for.</summary>
    /// <param name="incidentId">Incident identifier.</param>
    /// <param name="siteId">Site the incident happened at.</param>
    /// <param name="withTimeline">Whether the stub also answers the timeline call.</param>
    public void AddIncident(Guid incidentId, Guid siteId, bool withTimeline)
    {
        _incidents[incidentId] = new IncidentSummary(
            incidentId,
            siteId,
            "Alarm",
            "Open",
            "Alarm triggered (zone 1)",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            null);

        if (withTimeline)
        {
            _timelines[incidentId] =
            [
                new IncidentTimelineEntry(DateTimeOffset.UtcNow.AddMinutes(-5), "opened", "Incident opened"),
                new IncidentTimelineEntry(DateTimeOffset.UtcNow.AddMinutes(-4), "device-event", "Device event received")
            ];
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyCollection<IncidentSummary>> ListForSitesAsync(
        IReadOnlyCollection<Guid> siteIds,
        int take,
        CancellationToken cancellationToken)
    {
        RequestedSiteIds.Add(siteIds);
        return Task.FromResult<IReadOnlyCollection<IncidentSummary>>([]);
    }

    /// <inheritdoc />
    public Task<IncidentSummary?> GetAsync(Guid incidentId, CancellationToken cancellationToken) =>
        Task.FromResult(_incidents.TryGetValue(incidentId, out IncidentSummary? incident) ? incident : null);

    /// <inheritdoc />
    public Task<IReadOnlyCollection<IncidentTimelineEntry>> GetTimelineAsync(
        Guid incidentId,
        CancellationToken cancellationToken) =>
        Task.FromResult(_timelines.TryGetValue(incidentId, out IReadOnlyCollection<IncidentTimelineEntry>? timeline)
            ? timeline
            : []);
}
