using System.Net;
using System.Text;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlarmHub.UnitTests.Notifications;

/// <summary>
/// The notification service reads the site policy — contacts and quiet hours — from the API.
/// </summary>
/// <remarks>
/// The directory is the boundary between the address book and the delivery pipeline, so it is tested
/// on its own: duplicate addresses collapse and an unreachable API degrades to an empty policy
/// instead of throwing, because the caller then uses the operations inbox.
/// </remarks>
public sealed class SitePolicyDirectoryTests
{
    /// <summary>Contacts are distinct, blank rows are dropped and the window is parsed.</summary>
    [Fact]
    public async Task Directory_ReadsContactsAndQuietHours()
    {
        string ownerEmail = TestSettings.Email("owner");
        string guardEmail = TestSettings.Email("guard");

        string json = $$"""
            {
              "contacts": [
                { "id": "1b0e4e0a-0000-0000-0000-000000000001", "name": "Owner", "email": "{{ownerEmail}}" },
                { "id": "1b0e4e0a-0000-0000-0000-000000000002", "name": "Guard", "email": "{{guardEmail}}" },
                { "id": "1b0e4e0a-0000-0000-0000-000000000003", "name": "Owner again", "email": "{{ownerEmail.ToUpperInvariant()}}" },
                { "id": "1b0e4e0a-0000-0000-0000-000000000004", "name": "Broken", "email": " " }
              ],
              "quietHours": { "start": "23:00:00", "end": "07:00:00" },
              "timeZoneId": "Europe/Madrid"
            }
            """;

        HttpSitePolicyDirectory directory = CreateDirectory(
            new StubHandler(_ => JsonResponse(json, HttpStatusCode.OK)));

        SiteNotificationPolicy policy = await directory.GetPolicyAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(2, policy.Contacts.Count);
        Assert.Contains(ownerEmail, policy.Contacts);
        Assert.Contains(guardEmail, policy.Contacts);
        Assert.NotNull(policy.QuietHours);
        Assert.Equal(new TimeOnly(23, 0), policy.QuietHours!.Start);
        Assert.Equal("Europe/Madrid", policy.TimeZoneId);
    }

    /// <summary>A site without a window reports none, which means "notify around the clock".</summary>
    [Fact]
    public async Task Directory_ReturnsNoWindow_WhenTheSiteIsAlwaysAwake()
    {
        const string json = """{ "contacts": [], "quietHours": null, "timeZoneId": "Europe/Madrid" }""";

        HttpSitePolicyDirectory directory = CreateDirectory(
            new StubHandler(_ => JsonResponse(json, HttpStatusCode.OK)));

        SiteNotificationPolicy policy = await directory.GetPolicyAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Empty(policy.Contacts);
        Assert.Null(policy.QuietHours);
    }

    /// <summary>An unreachable API yields an empty policy, so the caller can fall back.</summary>
    [Fact]
    public async Task Directory_ReturnsEmpty_WhenApiFails()
    {
        HttpSitePolicyDirectory directory = CreateDirectory(
            new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        SiteNotificationPolicy policy = await directory.GetPolicyAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Empty(policy.Contacts);
        Assert.Null(policy.QuietHours);
    }

    private static HttpSitePolicyDirectory CreateDirectory(HttpMessageHandler handler)
    {
        HttpClient client = new(handler) { BaseAddress = new Uri(TestSettings.TestApiBaseAddress) };

        return new HttpSitePolicyDirectory(client, NullLogger<HttpSitePolicyDirectory>.Instance);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Handler that answers with whatever the test decides.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
