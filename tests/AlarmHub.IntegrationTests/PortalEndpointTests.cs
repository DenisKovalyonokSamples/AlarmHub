using System.Net;
using System.Net.Http.Json;
using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Panels;
using AlarmHub.Api.Domain.Sites;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The customer portal boundary: a portal token sees only its own panels, and the console token is
/// not allowed in at all.
/// </summary>
/// <remarks>
/// Data is seeded through the DbContext on purpose: the portal scopes deliberately exclude
/// <c>alarms.write</c>, so the arrangement under test is exactly the restricted one a customer has.
/// </remarks>
public sealed class PortalEndpointTests(PortalFactory factory) : IClassFixture<PortalFactory>
{
    /// <summary>The portal lists the panels of the signed-in customer only.</summary>
    [Fact]
    public async Task Portal_ListsOnlyOwnPanels()
    {
        HttpClient client = factory.CreateClient();

        Guid ownPanel = await SeedCustomerWithPanelAsync(factory.Email, "Calle Portal 1");
        await SeedCustomerWithPanelAsync($"someone-else+{Guid.NewGuid():N}@alarmhub.test", "Calle Portal 2");

        PortalPanelPayload[]? panels = await client.GetFromJsonAsync<PortalPanelPayload[]>("/portal/panels");

        Assert.NotNull(panels);
        Assert.Single(panels);
        Assert.Equal(ownPanel, panels![0].Id);
    }

    /// <summary>Arming through the portal changes the panel and rejects another customer's panel.</summary>
    [Fact]
    public async Task Portal_ArmsOwnPanel_AndHidesForeignPanels()
    {
        HttpClient client = factory.CreateClient();

        Guid ownPanel = await SeedCustomerWithPanelAsync(factory.Email, "Calle Portal 3");
        Guid foreignPanel = await SeedCustomerWithPanelAsync($"intruder+{Guid.NewGuid():N}@alarmhub.test", "Calle Portal 4");

        HttpResponseMessage armed = await client.PostAsync($"/portal/panels/{ownPanel}/arm", content: null);

        Assert.Equal(HttpStatusCode.OK, armed.StatusCode);
        PortalPanelPayload payload = (await armed.Content.ReadFromJsonAsync<PortalPanelPayload>())!;
        Assert.Equal("Armed", payload.ArmedState);

        HttpResponseMessage disarmed = await client.PostAsync($"/portal/panels/{ownPanel}/disarm", content: null);
        Assert.Equal(HttpStatusCode.OK, disarmed.StatusCode);

        // A panel that belongs to somebody else is indistinguishable from one that does not exist.
        HttpResponseMessage foreign = await client.PostAsync($"/portal/panels/{foreignPanel}/arm", content: null);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    /// <summary>A console token has no portal scope, so the portal API is closed to it.</summary>
    [Fact]
    public async Task ConsoleToken_IsRejectedByThePortal()
    {
        await using ApiFactory consoleFactory = new();
        await consoleFactory.InitializeAsync();

        try
        {
            HttpClient client = consoleFactory.CreateClient();
            HttpResponseMessage response = await client.GetAsync("/portal/panels");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        finally
        {
            await consoleFactory.DisposeAsync();
        }
    }

    /// <summary>Creates a customer with one site and one panel, returning the panel id.</summary>
    private async Task<Guid> SeedCustomerWithPanelAsync(string email, string street)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid panelId = Guid.Empty;

        await factory.WithDbContextAsync(async dbContext =>
        {
            // The fixture database is shared by the tests in this class, so the portal account is
            // reused when it already exists and only a new site and panel are added.
            Customer? existing = await dbContext.Customers.SingleOrDefaultAsync(candidate => candidate.Email == email);
            Customer customer = existing ?? Customer.Create($"Portal {email}", email, now);

            Site site = Site.Create(
                customer.Id,
                $"Site {street}",
                new Address(street, "Malaga", "29005", "ES"),
                "Europe/Madrid",
                now);

            AlarmPanel panel = AlarmPanel.Register(
                site.Id,
                $"PORTAL-{Guid.NewGuid():N}",
                "SectorPro 4G",
                now,
                out _);

            panelId = panel.Id;

            if (existing is null)
            {
                dbContext.Customers.Add(customer);
            }

            dbContext.Sites.Add(site);
            dbContext.Panels.Add(panel);

            await dbContext.SaveChangesAsync();
        });

        return panelId;
    }

    private sealed record PortalPanelPayload(
        Guid Id,
        string SerialNumber,
        string Model,
        string Status,
        string ArmedState);
}
