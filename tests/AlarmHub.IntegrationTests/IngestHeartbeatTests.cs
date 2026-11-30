using System.Net;
using System.Net.Http.Json;
using AlarmHub.Contracts.DeviceEvents;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// A panel that reports telemetry is alive: the registry must learn it, because the console shows
/// connectivity and the operations team reacts when a site stops calling.
/// </summary>
public sealed class IngestHeartbeatTests(IngestFactory factory) : IClassFixture<IngestFactory>
{
    /// <summary>An accepted event marks the panel as seen.</summary>
    [Fact]
    public async Task AcceptedEvent_ReportsHeartbeatForPanel()
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Panel-Key", "test-panel-key");

        Guid panelId = Guid.NewGuid();

        object payload = new
        {
            eventId = Guid.NewGuid(),
            panelId,
            occurredAt = DateTimeOffset.UtcNow,
            type = "AlarmTriggered",
            sequenceNumber = 1,
            payload = new Dictionary<string, string> { ["zone"] = "2" }
        };

        HttpResponseMessage response = await client.PostAsJsonAsync("/device-events", payload);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(panelId, factory.Heartbeats);
    }

    /// <summary>A duplicate still proves the panel is alive, so it must heartbeat as well.</summary>
    [Fact]
    public async Task DuplicateEvent_StillReportsHeartbeat()
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Panel-Key", "test-panel-key");

        Guid panelId = Guid.NewGuid();

        object payload = new
        {
            eventId = Guid.NewGuid(),
            panelId,
            occurredAt = DateTimeOffset.UtcNow,
            type = "TamperDetected",
            sequenceNumber = 2,
            payload = new Dictionary<string, string> { ["zone"] = "3" }
        };

        await client.PostAsJsonAsync("/device-events", payload);
        int afterFirst = factory.Heartbeats.Count(id => id == panelId);

        await client.PostAsJsonAsync("/device-events", payload);
        int afterDuplicate = factory.Heartbeats.Count(id => id == panelId);

        Assert.Equal(1, afterFirst);
        Assert.Equal(2, afterDuplicate);
    }

    /// <summary>An unknown event type is a client mistake: 400, not a server fault.</summary>
    [Fact]
    public async Task UnknownEventType_ReturnsBadRequest()
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Panel-Key", "test-panel-key");

        object payload = new
        {
            eventId = Guid.NewGuid(),
            panelId = Guid.NewGuid(),
            occurredAt = DateTimeOffset.UtcNow,
            type = "NotARealType",
            sequenceNumber = 3,
            payload = new Dictionary<string, string>()
        };

        HttpResponseMessage response = await client.PostAsJsonAsync("/device-events", payload);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

