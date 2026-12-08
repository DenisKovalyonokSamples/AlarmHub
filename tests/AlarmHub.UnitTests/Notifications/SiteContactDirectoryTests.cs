using System.Net;
using System.Text;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlarmHub.UnitTests.Notifications;

/// <summary>
/// The notification service reads the alert contacts from the API at send time.
/// </summary>
/// <remarks>
/// The directory is the boundary between the address book and the delivery pipeline, so it is tested
/// on its own: duplicate addresses collapse, and an unreachable API degrades to "no contacts" instead
/// of throwing, because the caller then uses the operations inbox.
/// </remarks>
public sealed class SiteContactDirectoryTests
{
    /// <summary>Addresses are distinct and blank rows are dropped.</summary>
    [Fact]
    public async Task Directory_ReturnsDistinctAddresses()
    {
        string ownerEmail = TestSettings.Email("owner");
        string guardEmail = TestSettings.Email("guard");

        string json = $$"""
            [
              { "id": "1b0e4e0a-0000-0000-0000-000000000001", "name": "Owner", "email": "{{ownerEmail}}" },
              { "id": "1b0e4e0a-0000-0000-0000-000000000002", "name": "Guard", "email": "{{guardEmail}}" },
              { "id": "1b0e4e0a-0000-0000-0000-000000000003", "name": "Owner again", "email": "{{ownerEmail.ToUpperInvariant()}}" },
              { "id": "1b0e4e0a-0000-0000-0000-000000000004", "name": "Broken", "email": " " }
            ]
            """;

        HttpSiteContactDirectory directory = CreateDirectory(
            new StubHandler(_ => JsonResponse(json, HttpStatusCode.OK)));

        IReadOnlyCollection<string> emails = await directory.GetEmailsAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(2, emails.Count);
        Assert.Contains(ownerEmail, emails);
        Assert.Contains(guardEmail, emails);
    }

    /// <summary>An unreachable API yields no contacts, so the caller can fall back.</summary>
    [Fact]
    public async Task Directory_ReturnsEmpty_WhenApiFails()
    {
        HttpSiteContactDirectory directory = CreateDirectory(
            new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

        IReadOnlyCollection<string> emails = await directory.GetEmailsAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Empty(emails);
    }

    private static HttpSiteContactDirectory CreateDirectory(HttpMessageHandler handler)
    {
        HttpClient client = new(handler) { BaseAddress = new Uri(TestSettings.TestApiBaseAddress) };

        return new HttpSiteContactDirectory(client, NullLogger<HttpSiteContactDirectory>.Instance);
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
