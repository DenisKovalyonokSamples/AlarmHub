using System.Net;
using System.Net.Http.Json;
using AlarmHub.Contracts.Panels;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Arm/disarm telemetry is state: ingest must forward it instead of opening an incident.
/// </summary>
public sealed class IngestArmedStateTests(IngestFactory factory) : IClassFixture<IngestFactory>
{
    /// <summary>An Armed event reaches the panel registry.</summary>
    [Fact]
    public async Task ArmedEvent_IsForwardedToTheRegistry()
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Panel-Key", "test-panel-key");

        object payload = new
        {
            eventId = Guid.NewGuid(),
            panelId = Guid.NewGuid(),
            occurredAt = DateTimeOffset.UtcNow,
            type = "Armed",
            sequenceNumber = 4,
            payload = new Dictionary<string, string>()
        };

        HttpResponseMessage response = await client.PostAsJsonAsync("/device-events", payload);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(PanelArmedState.Armed, factory.ReportedArmedStates);
    }

    /// <summary>A Disarmed event reports the opposite state.</summary>
    [Fact]
    public async Task DisarmedEvent_IsForwardedToTheRegistry()
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Panel-Key", "test-panel-key");

        object payload = new
        {
            eventId = Guid.NewGuid(),
            panelId = Guid.NewGuid(),
            occurredAt = DateTimeOffset.UtcNow,
            type = "Disarmed",
            sequenceNumber = 5,
            payload = new Dictionary<string, string>()
        };

        HttpResponseMessage response = await client.PostAsJsonAsync("/device-events", payload);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(PanelArmedState.Disarmed, factory.ReportedArmedStates);
    }
}
