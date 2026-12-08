using AlarmHub.TestSupport;
using System.Net;
using System.Net.Http.Json;
using AlarmHub.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Retry behaviour of the notifications API: the support action that redelivers a failed message.
/// </summary>
public sealed class NotificationRetryTests(NotificationsFactory factory) : IClassFixture<NotificationsFactory>
{
    /// <summary>A failed delivery is retried, marked as sent and handed to the provider.</summary>
    [Fact]
    public async Task RetryingFailedNotification_DeliversAndMarksItSent()
    {
        Guid id = await factory.SeedNotificationAsync(NotificationStatus.Failed);
        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync($"/api/notifications/{id}/retry", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        NotificationPayload payload = (await response.Content.ReadFromJsonAsync<NotificationPayload>())!;
        Assert.Equal("Sent", payload.Status);
        Assert.NotNull(payload.SentAt);
        Assert.Null(payload.LastError);
        Assert.Contains(TestSettings.DefaultRecipient, factory.DeliveredRecipients);

        await factory.WithDbContextAsync(async dbContext =>
        {
            NotificationRecord stored = await dbContext.Notifications.SingleAsync(row => row.Id == id);
            Assert.Equal(NotificationStatus.Sent, stored.Status);
        });
    }

    /// <summary>A notification that already left the building is not sent twice.</summary>
    [Fact]
    public async Task RetryingSentNotification_ReturnsConflict()
    {
        Guid id = await factory.SeedNotificationAsync(NotificationStatus.Pending);
        HttpClient client = factory.CreateClient();

        HttpResponseMessage first = await client.PostAsync($"/api/notifications/{id}/retry", content: null);
        HttpResponseMessage second = await client.PostAsync($"/api/notifications/{id}/retry", content: null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    /// <summary>Unknown identifiers are a plain 404, not a silent success.</summary>
    [Fact]
    public async Task RetryingUnknownNotification_ReturnsNotFound()
    {
        HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.PostAsync(
            $"/api/notifications/{Guid.NewGuid()}/retry",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Shape of the notification response used by the tests.</summary>
    private sealed record NotificationPayload(
        Guid Id,
        Guid IncidentId,
        Guid SiteId,
        string Channel,
        string Recipient,
        string Subject,
        string Status,
        int Attempts,
        DateTimeOffset? SentAt,
        string? LastError);
}
