using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;
using AlarmHub.Api.Domain.Panels;
using AlarmHub.Contracts.Panels;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Arming and disarming: an operator action that decides whether zone activity is an alarm.
/// </summary>
public sealed class PanelArmingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>The console action arms the panel and the state is stored with its timestamp.</summary>
    [Fact]
    public async Task ArmAndDisarm_ChangeTheStoredState()
    {
        HttpClient client = factory.CreateClient();
        Guid panelId = await CreatePanelAsync(client);

        HttpResponseMessage armed = await client.PostAsync($"/api/panels/{panelId}/arm", content: null);
        Assert.Equal(HttpStatusCode.OK, armed.StatusCode);

        await factory.WithDbContextAsync(async dbContext =>
        {
            AlarmPanel panel = await dbContext.Panels.SingleAsync(candidate => candidate.Id == panelId);
            Assert.Equal(PanelArmedState.Armed, panel.ArmedState);
            Assert.NotNull(panel.ArmedStateChangedAt);
        });

        HttpResponseMessage disarmed = await client.PostAsync($"/api/panels/{panelId}/disarm", content: null);
        Assert.Equal(HttpStatusCode.OK, disarmed.StatusCode);

        PanelPayload payload = (await disarmed.Content.ReadFromJsonAsync<PanelPayload>())!;
        Assert.Equal("Disarmed", payload.ArmedState);
    }

    /// <summary>Telemetry from the panel reaches the same column through the internal endpoint.</summary>
    [Fact]
    public async Task InternalArmedState_IsStored()
    {
        HttpClient client = factory.CreateClient();
        Guid panelId = await CreatePanelAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/internal/panels/{panelId}/armed-state",
            new { armedState = "Armed" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        await factory.WithDbContextAsync(async dbContext =>
        {
            AlarmPanel panel = await dbContext.Panels.SingleAsync(candidate => candidate.Id == panelId);
            Assert.Equal(PanelArmedState.Armed, panel.ArmedState);
        });
    }

    /// <summary>Arming an unknown panel is a 404, not a silent success.</summary>
    [Fact]
    public async Task ArmingUnknownPanel_ReturnsNotFound()
    {
        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync(
            $"/api/panels/{Guid.NewGuid()}/arm",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<Guid> CreatePanelAsync(HttpClient client)
    {
        HttpResponseMessage customerResponse = await client.PostAsJsonAsync("/api/customers", new
        {
            name = "Arming Homes",
            email = TestSettings.CustomerEmail("arming")
        });
        customerResponse.EnsureSuccessStatusCode();
        IdPayload customer = (await customerResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        HttpResponseMessage siteResponse = await client.PostAsJsonAsync("/api/sites", new
        {
            customerId = customer.Id,
            name = "Arming site",
            street = "Calle Larios 3",
            city = "Malaga",
            postalCode = "29005",
            countryCode = "ES",
            timeZoneId = "Europe/Madrid"
        });
        siteResponse.EnsureSuccessStatusCode();
        IdPayload site = (await siteResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        HttpResponseMessage panelResponse = await client.PostAsJsonAsync("/api/panels", new
        {
            siteId = site.Id,
            serialNumber = $"ARM-{Guid.NewGuid():N}",
            model = "SectorPro 4G"
        });
        panelResponse.EnsureSuccessStatusCode();
        IdPayload panel = (await panelResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        return panel.Id;
    }

    private sealed record IdPayload(Guid Id);
    private sealed record PanelPayload(Guid Id, string ArmedState);
}
