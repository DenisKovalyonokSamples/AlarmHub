using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;
using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Sites;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Alert contacts: every site keeps the list of people who are woken up when an incident opens.
/// </summary>
public sealed class SiteContactsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>Operators can add a contact and see it in the list.</summary>
    [Fact]
    public async Task Operator_AddsAndListsContacts()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client, "Calle Contactos 1");
        string guardEmail = TestSettings.Email("guard");

        HttpResponseMessage added = await client.PostAsJsonAsync($"/api/sites/{siteId}/contacts", new
        {
            name = "Night guard",
            email = guardEmail
        });

        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        ContactPayload[]? contacts = await client.GetFromJsonAsync<ContactPayload[]>($"/api/sites/{siteId}/contacts");

        Assert.NotNull(contacts);
        Assert.Single(contacts!);
        Assert.Equal(guardEmail, contacts![0].Email);
    }

    /// <summary>The same address cannot be added twice to one site.</summary>
    [Fact]
    public async Task DuplicateEmail_IsRejected()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client, "Calle Contactos 2");
        string ownerEmail = TestSettings.Email("owner");

        var payload = new { name = "Owner", email = ownerEmail };

        HttpResponseMessage first = await client.PostAsJsonAsync($"/api/sites/{siteId}/contacts", payload);
        HttpResponseMessage second = await client.PostAsJsonAsync($"/api/sites/{siteId}/contacts", payload);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    /// <summary>A removed contact no longer receives anything.</summary>
    [Fact]
    public async Task Contact_CanBeRemoved()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client, "Calle Contactos 3");
        string temporaryEmail = TestSettings.Email("temporary");

        HttpResponseMessage added = await client.PostAsJsonAsync($"/api/sites/{siteId}/contacts", new
        {
            name = "Temporary",
            email = temporaryEmail
        });

        ContactPayload created = (await added.Content.ReadFromJsonAsync<ContactPayload>())!;

        HttpResponseMessage removed = await client.DeleteAsync($"/api/sites/{siteId}/contacts/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        ContactPayload[]? contacts = await client.GetFromJsonAsync<ContactPayload[]>($"/api/sites/{siteId}/contacts");
        Assert.Empty(contacts!);
    }

    /// <summary>The internal route is what the notification service reads.</summary>
    [Fact]
    public async Task InternalRoute_ReturnsAddresses()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client, "Calle Contactos 4");
        string deskEmail = TestSettings.Email("desk");

        await client.PostAsJsonAsync($"/api/sites/{siteId}/contacts", new
        {
            name = "Alert desk",
            email = deskEmail
        });

        // The internal route carries no auth requirement: it is reachable only inside the cluster.
        InternalContactPayload[]? contacts =
            await client.GetFromJsonAsync<InternalContactPayload[]>($"/internal/sites/{siteId}/contacts");

        Assert.NotNull(contacts);
        Assert.Single(contacts!);
        Assert.Equal(deskEmail, contacts![0].Email);
    }

    private static async Task<Guid> SeedSiteAsync(HttpClient client, string street)
    {
        HttpResponseMessage customerResponse = await client.PostAsJsonAsync("/api/customers", new
        {
            name = $"Contacts {street}",
            email = TestSettings.Email("contacts")
        });

        customerResponse.EnsureSuccessStatusCode();
        IdPayload customer = (await customerResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        HttpResponseMessage siteResponse = await client.PostAsJsonAsync("/api/sites", new
        {
            customerId = customer.Id,
            name = $"Site {street}",
            street,
            city = "Malaga",
            postalCode = "29005",
            countryCode = "ES",
            timeZoneId = "Europe/Madrid"
        });

        siteResponse.EnsureSuccessStatusCode();
        IdPayload site = (await siteResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        return site.Id;
    }

    private sealed record IdPayload(Guid Id);

    private sealed record ContactPayload(Guid Id, Guid SiteId, string Name, string Email);

    private sealed record InternalContactPayload(Guid Id, string Name, string Email);
}
