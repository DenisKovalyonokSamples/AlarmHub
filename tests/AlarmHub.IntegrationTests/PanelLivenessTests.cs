using AlarmHub.TestSupport;
using System.Net.Http.Json;
using AlarmHub.Api.Domain.Panels;
using AlarmHub.Api.Infrastructure.Panels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Liveness sweeps: a panel that stops calling must end up offline, because a site that looks
/// protected while it is not is the worst outcome for an alarm company.
/// </summary>
public sealed class PanelLivenessTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A silent online panel is flipped to offline by one sweep.</summary>
    [Fact]
    public async Task Sweep_MarksSilentPanelOffline()
    {
        HttpClient client = factory.CreateClient();
        Guid panelId = await CreatePanelAsync(client);

        await client.PostAsync($"/internal/panels/{panelId}/heartbeat", content: null);

        // Two hours without a single heartbeat.
        factory.Clock.Advance(TimeSpan.FromHours(2));

        int changed = await SweepAsync();

        Assert.True(changed >= 1);

        await factory.WithDbContextAsync(async dbContext =>
        {
            AlarmPanel panel = await dbContext.Panels.SingleAsync(candidate => candidate.Id == panelId);
            Assert.Equal(PanelStatus.Offline, panel.Status);
            Assert.NotNull(panel.LastSeenAt);
        });
    }

    /// <summary>A panel that never reported is not "offline": it is simply unknown.</summary>
    [Fact]
    public async Task Sweep_LeavesNeverSeenPanelsUnknown()
    {
        HttpClient client = factory.CreateClient();
        Guid panelId = await CreatePanelAsync(client);

        factory.Clock.Advance(TimeSpan.FromHours(2));
        await SweepAsync();

        await factory.WithDbContextAsync(async dbContext =>
        {
            AlarmPanel panel = await dbContext.Panels.SingleAsync(candidate => candidate.Id == panelId);
            Assert.Equal(PanelStatus.Unknown, panel.Status);
        });
    }

    private async Task<int> SweepAsync()
    {
        using IServiceScope scope = factory.Services.CreateScope();
        PanelOfflineSweeper sweeper = scope.ServiceProvider.GetRequiredService<PanelOfflineSweeper>();
        return await sweeper.SweepAsync(CancellationToken.None);
    }

    private static async Task<Guid> CreatePanelAsync(HttpClient client)
    {
        HttpResponseMessage customerResponse = await client.PostAsJsonAsync("/api/customers", new
        {
            name = "Liveness Homes",
            email = TestSettings.CustomerEmail("liveness")
        });
        customerResponse.EnsureSuccessStatusCode();
        IdPayload customer = (await customerResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        HttpResponseMessage siteResponse = await client.PostAsJsonAsync("/api/sites", new
        {
            customerId = customer.Id,
            name = "Liveness site",
            street = "Calle Larios 4",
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
            serialNumber = $"LIVE-{Guid.NewGuid():N}",
            model = "SectorPro 4G"
        });
        panelResponse.EnsureSuccessStatusCode();
        IdPayload panel = (await panelResponse.Content.ReadFromJsonAsync<IdPayload>())!;

        return panel.Id;
    }

    private sealed record IdPayload(Guid Id);
}
