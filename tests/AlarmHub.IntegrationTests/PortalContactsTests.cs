using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;
using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Sites;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The customer edits alert contacts from the portal, and only for their own sites.
/// </summary>
public sealed class PortalContactsTests(PortalFactory factory) : IClassFixture<PortalFactory>
{
    /// <summary>A customer can add a contact to their own site and read it back.</summary>
    [Fact]
    public async Task Portal_ManagesContactsOfOwnSite()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(factory.Email, "Calle Portal Contactos 1");

        HttpResponseMessage added = await client.PostAsJsonAsync($"/portal/sites/{siteId}/contacts", new
        {
            name = "Owner",
            email = TestSettings.Email("owner")
        });

        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        ContactPayload[]? contacts = await client.GetFromJsonAsync<ContactPayload[]>($"/portal/sites/{siteId}/contacts");

        Assert.NotNull(contacts);
        Assert.Single(contacts!);
    }

    /// <summary>Another customer's site answers 404 for both reading and writing.</summary>
    [Fact]
    public async Task Portal_RejectsForeignSites()
    {
        HttpClient client = factory.CreateClient();
        Guid ownSite = await SeedSiteAsync(factory.Email, "Calle Portal Contactos 2");
        Guid foreignSite = await SeedSiteAsync(TestSettings.Email("other"), "Calle Portal Contactos 3");

        HttpResponseMessage foreignList = await client.GetAsync($"/portal/sites/{foreignSite}/contacts");
        HttpResponseMessage ownList = await client.GetAsync($"/portal/sites/{ownSite}/contacts");

        Assert.Equal(HttpStatusCode.NotFound, foreignList.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ownList.StatusCode);

        HttpResponseMessage foreignAdd = await client.PostAsJsonAsync($"/portal/sites/{foreignSite}/contacts", new
        {
            name = "Intruder",
            email = TestSettings.Email("intruder")
        });

        Assert.Equal(HttpStatusCode.NotFound, foreignAdd.StatusCode);
    }

    /// <summary>Removing a contact works from the portal as well.</summary>
    [Fact]
    public async Task Portal_RemovesContact()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(factory.Email, "Calle Portal Contactos 4");

        HttpResponseMessage added = await client.PostAsJsonAsync($"/portal/sites/{siteId}/contacts", new
        {
            name = "Temporary",
            email = TestSettings.Email("temporary")
        });

        ContactPayload created = (await added.Content.ReadFromJsonAsync<ContactPayload>())!;

        HttpResponseMessage removed = await client.DeleteAsync($"/portal/sites/{siteId}/contacts/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
    }

    private async Task<Guid> SeedSiteAsync(string email, string street)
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

    private sealed record ContactPayload(Guid Id, string Name, string Email);
}
