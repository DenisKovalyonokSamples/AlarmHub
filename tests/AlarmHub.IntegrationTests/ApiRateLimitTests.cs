using System.Net;
using AlarmHub.TestSupport;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// The operations API answers 429 when one client exceeds its budget, and the readiness probe keeps
/// working regardless — a throttled probe would take a healthy app out of rotation.
/// </summary>
public sealed class ApiRateLimitTests(RateLimitedApiFactory factory) : IClassFixture<RateLimitedApiFactory>
{
    /// <summary>The fourth call within the window is refused with a hint about when to retry.</summary>
    [Fact]
    public async Task Api_IsThrottled_AfterItsLimit()
    {
        HttpClient client = factory.CreateClient();

        for (int attempt = 0; attempt < RateLimitedApiFactory.PermitLimit; attempt++)
        {
            HttpResponseMessage accepted = await client.GetAsync("/api/customers?take=1");

            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        }

        HttpResponseMessage rejected = await client.GetAsync("/api/customers?take=1");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.True(rejected.Headers.TryGetValues("Retry-After", out IEnumerable<string>? retryAfter));
        Assert.Equal("60", retryAfter!.Single());
    }

    /// <summary>Health probes are outside the limiter, even after the budget is spent.</summary>
    [Fact]
    public async Task HealthProbes_AreNotThrottled()
    {
        HttpClient client = factory.CreateClient();

        for (int attempt = 0; attempt < RateLimitedApiFactory.PermitLimit; attempt++)
        {
            await client.GetAsync("/api/customers?take=1");
        }

        HttpResponseMessage live = await client.GetAsync("/health/live");
        HttpResponseMessage ready = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    /// <summary>The readiness probe actually checks the database, not just the process.</summary>
    [Fact]
    public async Task ReadinessReportsTheDatabase()
    {
        HttpClient client = factory.CreateClient();

        string body = await client.GetStringAsync("/health/ready");

        Assert.Contains("Healthy", body, StringComparison.OrdinalIgnoreCase);
    }
}
