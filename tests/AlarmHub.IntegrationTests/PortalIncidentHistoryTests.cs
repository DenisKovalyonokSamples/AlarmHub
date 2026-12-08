using System.Net.Http.Json;
using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Sites;
using AlarmHub.Api.Infrastructure.Incidents;
using Microsoft.Extensions.DependencyInjection;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Portal incident history: the API resolves the customer's sites and asks processing only for those.
/// </summary>
/// <remarks>
/// The incident service is replaced by a stub so the test stays focused on the authorization boundary;
/// the real HTTP hop is covered by the site-filter test against the processing service.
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

        StubIncidentDirectory stub = (StubIncidentDirectory)factory.Services.GetRequiredService<IIncidentDirectory>();
        IReadOnlyCollection<Guid> requested = Assert.Single(stub.RequestedSiteIds);

        Assert.Contains(ownSite, requested);
        Assert.DoesNotContain(otherSite, requested);
    }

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
}

/// <summary>Recording stub registered by <see cref="PortalFactory"/>.</summary>
public sealed class StubIncidentDirectory : IIncidentDirectory
{
    /// <summary>Site id lists the API requested, in call order.</summary>
    public List<IReadOnlyCollection<Guid>> RequestedSiteIds { get; } = [];

    /// <inheritdoc />
    public Task<IReadOnlyCollection<IncidentSummary>> ListForSitesAsync(
        IReadOnlyCollection<Guid> siteIds,
        int take,
        CancellationToken cancellationToken)
    {
        RequestedSiteIds.Add(siteIds);
        return Task.FromResult<IReadOnlyCollection<IncidentSummary>>([]);
    }
}
