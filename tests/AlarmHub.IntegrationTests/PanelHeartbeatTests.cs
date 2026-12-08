using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using AlarmHub.Api.Domain.Panels;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The heartbeat endpoint that ingest calls after accepting telemetry: it keeps the panel registry
/// up to date so the console can show whether a site is protected right now.
/// </summary>
public sealed class PanelHeartbeatTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A heartbeat marks the panel online and stores the moment it was seen.</summary>
    [Fact]
    public async Task Heartbeat_MarksPanelOnline()
    {
        HttpClient client = factory.CreateClient();

        (Guid panelId, _) = await CreatePanelAsync(client);

        HttpResponseMessage response = await client.PostAsync(
            $"/internal/panels/{panelId}/heartbeat",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        await factory.WithDbContextAsync(async dbContext =>
        {
            AlarmPanel panel = await dbContext.Panels.SingleAsync(candidate => candidate.Id == panelId);
            Assert.Equal(PanelStatus.Online, panel.Status);
            Assert.NotNull(panel.LastSeenAt);
        });
    }

    /// <summary>A decommissioned panel is reported as missing, so ingest can stop retrying.</summary>
    [Fact]
    public async Task Heartbeat_ForUnknownPanel_ReturnsNotFound()
    {
        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync(
            $"/internal/panels/{Guid.NewGuid()}/heartbeat",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<(Guid PanelId, string SerialNumber)> CreatePanelAsync(HttpClient client)
    {
        object customerBody = new
        {
            name = "Heartbeat Homes",
            email = TestSettings.CustomerEmail("heartbeat")
        };

        HttpResponseMessage customerResponse = await client.PostAsJsonAsync("/api/customers", customerBody);
        customerResponse.EnsureSuccessStatusCode();
        CustomerPayload customer = (await customerResponse.Content.ReadFromJsonAsync<CustomerPayload>())!;

        object siteBody = new
        {
            customerId = customer.Id,
            name = "Live site",
            street = "Calle Larios 2",
            city = "Malaga",
            postalCode = "29005",
            countryCode = "ES",
            timeZoneId = "Europe/Madrid"
        };

        HttpResponseMessage siteResponse = await client.PostAsJsonAsync("/api/sites", siteBody);
        siteResponse.EnsureSuccessStatusCode();
        SitePayload site = (await siteResponse.Content.ReadFromJsonAsync<SitePayload>())!;

        object panelBody = new
        {
            siteId = site.Id,
            serialNumber = $"HB-{Guid.NewGuid():N}",
            model = "SectorPro 4G"
        };

        HttpResponseMessage panelResponse = await client.PostAsJsonAsync("/api/panels", panelBody);
        panelResponse.EnsureSuccessStatusCode();
        PanelPayload panel = (await panelResponse.Content.ReadFromJsonAsync<PanelPayload>())!;

        return (panel.Id, panel.SerialNumber);
    }

    private sealed record CustomerPayload(Guid Id);
    private sealed record SitePayload(Guid Id);
    private sealed record PanelPayload(Guid Id, string SerialNumber);
}
