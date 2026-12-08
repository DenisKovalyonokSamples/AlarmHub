using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Operators set the window during which only alarms may reach a customer, and can remove it again.
/// </summary>
public sealed class SiteQuietHoursTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>Setting the window stores it and the site detail returns it.</summary>
    [Fact]
    public async Task QuietHours_AreStoredAndReturned()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client);

        HttpResponseMessage response = await client.PutAsJsonAsync($"/api/sites/{siteId}/quiet-hours", new
        {
            start = "23:00",
            end = "07:00"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        SiteDetail? site = await client.GetFromJsonAsync<SiteDetail>($"/api/sites/{siteId}");

        Assert.NotNull(site?.QuietHours);
        Assert.Equal("23:00", site!.QuietHours!.Start);
        Assert.Equal("07:00", site.QuietHours.End);
    }

    /// <summary>A window without length is refused with a validation problem.</summary>
    [Fact]
    public async Task EmptyWindow_IsRefused()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client);

        HttpResponseMessage response = await client.PutAsJsonAsync($"/api/sites/{siteId}/quiet-hours", new
        {
            start = "08:00",
            end = "08:00"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>Removing the window returns the site to round-the-clock notification.</summary>
    [Fact]
    public async Task QuietHours_CanBeRemoved()
    {
        HttpClient client = factory.CreateClient();
        Guid siteId = await SeedSiteAsync(client);

        await client.PutAsJsonAsync($"/api/sites/{siteId}/quiet-hours", new { start = "23:00", end = "07:00" });

        HttpResponseMessage removed = await client.DeleteAsync($"/api/sites/{siteId}/quiet-hours");

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        SiteDetail? site = await client.GetFromJsonAsync<SiteDetail>($"/api/sites/{siteId}");
        Assert.Null(site?.QuietHours);
    }

    /// <summary>An unknown site is a 404, not a silent success.</summary>
    [Fact]
    public async Task UnknownSite_IsNotFound()
    {
        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PutAsJsonAsync($"/api/sites/{Guid.NewGuid()}/quiet-hours", new
        {
            start = "23:00",
            end = "07:00"
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<Guid> SeedSiteAsync(HttpClient client)
    {
        HttpResponseMessage customerResponse = await client.PostAsJsonAsync("/api/customers", new
        {
            name = "Quiet hours",
            email = TestSettings.CustomerEmail("quiet")
        });

        customerResponse.EnsureSuccessStatusCode();
        IdPayload customer = (await customerResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        HttpResponseMessage siteResponse = await client.PostAsJsonAsync("/api/sites", new
        {
            customerId = customer.Id,
            name = "Casa silenciosa",
            street = "Calle Silencio 1",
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

    private sealed record QuietHoursPayload(string Start, string End);

    private sealed record SiteDetail(Guid Id, string Name, QuietHoursPayload? QuietHours);
}

