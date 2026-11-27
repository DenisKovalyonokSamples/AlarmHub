extern alias AlarmHubIdentity;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Boots the identity service against a throwaway PostgreSQL container.
/// </summary>
/// <remarks>
/// OpenIddict stores clients and tokens in the database, so the sign-in flow cannot be tested against
/// an in-memory provider: the seeded client, its redirect URIs and its PKCE requirement all have to
/// survive a round trip through EF Core for the test to mean anything.
/// </remarks>
public sealed class IdentityFactory : WebApplicationFactory<AlarmHubIdentity::Program>, IAsyncLifetime
{
    /// <summary>Password the sign-in form expects in the development environment.</summary>
    public const string DevPassword = "dev";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_identity")
        .WithUsername("alarm")
        .WithPassword("alarm")
        .Build();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
    }

    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync()
    {
        await _postgres.DisposeAsync();
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Identity"] = _postgres.GetConnectionString(),
                ["Identity:DevPassword"] = DevPassword,
                // The seeder reads this only in development; a fixed value keeps the test deterministic.
                ["Identity:DemoClientSecret"] = "test-secret"
            });
        });
    }

    /// <summary>Creates an HTTP client that does not follow redirects, so the code can be read.</summary>
    public HttpClient CreateNonRedirectingClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
}
