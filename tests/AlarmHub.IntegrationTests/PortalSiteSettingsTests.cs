using System.Net;
using System.Net.Http.Json;
using AlarmHub.TestSupport;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The customer edits the site from the portal: its name and the window during which only alarms may
/// reach them. Another customer's site stays invisible (404, not 403).
/// </summary>
public sealed class PortalSiteSettingsTests(PortalFactory factory) : IClassFixture<PortalFactory>
{
    /// <summary>A customer renames their own site and sees the new name in the panel list.</summary>
    [Fact]
    public async Task Portal_RenamesOwnSite()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteWithPanelAsync(factory.Email, "Calle Rename 1");

        HttpResponseMessage response = await client.PutAsJsonAsync($"/portal/sites/{siteId}", new
        {
            name = "Casa nueva"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        PortalPanelPayload[]? panels = await client.GetFromJsonAsync<PortalPanelPayload[]>("/portal/panels");
        Assert.NotNull(panels);
        Assert.Contains(panels!, panel => panel.SiteName == "Casa nueva");
    }

    /// <summary>The quiet window set from the portal comes back on the panel and can be removed.</summary>
    [Fact]
    public async Task Portal_SetsAndClearsQuietHours()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteWithPanelAsync(factory.Email, "Calle Quiet 1");

        HttpResponseMessage saved = await client.PutAsJsonAsync($"/portal/sites/{siteId}/quiet-hours", new
        {
            start = "22:30",
            end = "06:30"
        });

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        PortalPanelPayload[]? panels = await client.GetFromJsonAsync<PortalPanelPayload[]>("/portal/panels");
        PortalPanelPayload panel = Assert.Single(panels!, candidate => candidate.SiteId == siteId);
        Assert.Equal("22:30", panel.SiteQuietHours?.Start);
        Assert.Equal("06:30", panel.SiteQuietHours?.End);

        HttpResponseMessage removed = await client.DeleteAsync($"/portal/sites/{siteId}/quiet-hours");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        panels = await client.GetFromJsonAsync<PortalPanelPayload[]>("/portal/panels");
        Assert.Null(Assert.Single(panels!, candidate => candidate.SiteId == siteId).SiteQuietHours);
    }

    /// <summary>A window without length is refused with a 400 and a readable message.</summary>
    [Fact]
    public async Task Portal_RejectsEmptyWindow()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteWithPanelAsync(factory.Email, "Calle Quiet 2");

        HttpResponseMessage response = await client.PutAsJsonAsync($"/portal/sites/{siteId}/quiet-hours", new
        {
            start = "08:00",
            end = "08:00"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>Another customer's site answers 404 for rename and quiet hours alike.</summary>
    [Fact]
    public async Task Portal_RejectsForeignSite()
    {
        HttpClient client = factory.CreateClient();
        Guid foreignSite = await SeedSiteWithPanelAsync(TestSettings.Email("foreign-settings"), "Calle Quiet 3");

        // The seeded customer owns it; the portal token belongs to the factory account.
        HttpResponseMessage rename = await client.PutAsJsonAsync($"/portal/sites/{foreignSite}", new { name = "Hijacked" });
        HttpResponseMessage quiet = await client.PutAsJsonAsync($"/portal/sites/{foreignSite}/quiet-hours", new
        {
            start = "23:00",
            end = "07:00"
        });

        Assert.Equal(HttpStatusCode.NotFound, rename.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, quiet.StatusCode);
    }

    private async Task<Guid> SeedSiteWithPanelAsync(string email, string street)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid siteId = Guid.Empty;

        await factory.WithDbContextAsync(async dbContext =>
        {
            var existing = dbContext.Customers.SingleOrDefault(candidate => candidate.Email == email);
            var customer = existing ?? AlarmHub.Api.Domain.Customers.Customer.Create($"Portal {email}", email, now);

            var site = AlarmHub.Api.Domain.Sites.Site.Create(
                customer.Id,
                $"Site {street}",
                new AlarmHub.Api.Domain.Sites.Address(street, "Malaga", "29005", "ES"),
                "Europe/Madrid",
                now);

            var panel = AlarmHub.Api.Domain.Panels.AlarmPanel.Register(
                site.Id,
                $"PORTAL-SET-{Guid.NewGuid():N}",
                "SectorPro 4G",
                now,
                out _);

            siteId = site.Id;

            if (existing is null)
            {
                dbContext.Customers.Add(customer);
            }

            dbContext.Sites.Add(site);
            dbContext.Panels.Add(panel);

            await dbContext.SaveChangesAsync();
        });

        return siteId;
    }

    private sealed record QuietHoursPayload(string Start, string End);

    private sealed record PortalPanelPayload(
        Guid Id,
        Guid SiteId,
        string SerialNumber,
        string SiteName,
        QuietHoursPayload? SiteQuietHours);
}

