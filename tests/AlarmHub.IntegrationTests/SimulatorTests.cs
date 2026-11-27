using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The demo simulator must produce the same durable state as a real panel, because the console relies
/// on it to create incidents end to end.
/// </summary>
public sealed class SimulatorTests(IngestFactory factory) : IClassFixture<IngestFactory>
{
    /// <summary>A simulated alarm is stored and queued in the outbox for the dispatcher.</summary>
    [Fact]
    public async Task SimulatingAlarm_StoresEventAndOutboxMessage()
    {
        HttpClient client = factory.CreateClient();
        Guid panelId = Guid.NewGuid();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/internal/simulate-alarm",
            new { panelId, type = "AlarmTriggered", zone = "3" });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        SimulatedAlarmResult result = (await response.Content.ReadFromJsonAsync<SimulatedAlarmResult>())!;
        Assert.Equal("queued", result.Status);

        await factory.WithDbContextAsync(async dbContext =>
        {
            Assert.True(await dbContext.DeviceEvents.AnyAsync(record => record.EventId == result.EventId));

            // The dispatcher may publish the row before this assertion runs, so the test checks that
            // the outbox message exists rather than that it is still pending.
            Assert.True(await dbContext.OutboxMessages.AnyAsync(message => message.Type == "DeviceEventReceivedV1"));
        });
    }

    /// <summary>Shape of the simulator response.</summary>
    private sealed record SimulatedAlarmResult(Guid EventId, string Status);
}
