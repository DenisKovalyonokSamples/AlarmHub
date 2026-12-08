using System.Net;
using System.Net.Http.Json;
using AlarmHub.Contracts.DeviceEvents;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// A single panel cannot flood the queue: the limiter is partitioned per panel key and answers 429.
/// </summary>
/// <remarks>
/// The limit is lowered in the factory (three events per minute) so the test does not need to send a
/// hundred requests; the production value lives in configuration, not in code.
/// </remarks>
public sealed class IngestRateLimitTests(ThrottledIngestFactory factory) : IClassFixture<ThrottledIngestFactory>
{
    /// <summary>The fourth event from one panel is refused, and the answer says when to retry.</summary>
    [Fact]
    public async Task Panel_IsThrottled_AfterItsLimit()
    {
        HttpClient client = factory.CreateClient();
        string panelKey = $"throttle-{Guid.NewGuid():N}";

        for (int attempt = 0; attempt < ThrottledIngestFactory.PermitLimit; attempt++)
        {
            HttpResponseMessage accepted = await SendAsync(client, panelKey);

            Assert.True(
                accepted.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK,
                $"attempt {attempt + 1} returned {accepted.StatusCode}");
        }

        HttpResponseMessage rejected = await SendAsync(client, panelKey);

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.TryGetValues("Retry-After", out IEnumerable<string>? retryAfter));
        Assert.Equal("60", retryAfter!.Single());
    }

    /// <summary>Another panel keeps working while the first one is throttled.</summary>
    [Fact]
    public async Task Throttling_IsPartitionedPerPanel()
    {
        HttpClient client = factory.CreateClient();
        string noisyPanel = $"noisy-{Guid.NewGuid():N}";

        // Exhaust the noisy panel's window.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            await SendAsync(client, noisyPanel);
        }

        HttpResponseMessage quietPanel = await SendAsync(client, $"quiet-{Guid.NewGuid():N}");

        Assert.True(
            quietPanel.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.OK,
            $"the second panel was refused with {quietPanel.StatusCode}");
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string panelKey)
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/device-events")
        {
            Content = JsonContent.Create(new
            {
                eventId = Guid.NewGuid(),
                panelId = Guid.NewGuid(),
                occurredAt = DateTimeOffset.UtcNow,
                type = nameof(DeviceEventType.Heartbeat),
                sequenceNumber = 1,
                payload = new { }
            })
        };

        request.Headers.Add("X-Panel-Key", panelKey);

        return client.SendAsync(request);
    }
}
