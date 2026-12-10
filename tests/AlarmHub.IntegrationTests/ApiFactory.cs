using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Boots the API against a throwaway PostgreSQL container.
/// </summary>
/// <remarks>
/// A real database is used on purpose: the interesting bugs live in the EF mapping (owned types,
/// unique indexes, enum conversions), and an in-memory provider would hide them.
/// </remarks>
public class ApiFactory : WebApplicationFactory<Customer>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_api")
        .WithUsername("alarm")
        .WithPassword("alarm")
        .Build();

    /// <summary>Clock the tests can advance.</summary>
    public MutableTimeProvider Clock { get; } = new();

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

        builder.ConfigureTestServices(services =>
        {
            // Tests bypass the token issuer but keep the same authorization policies in play.
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

            // Time is controlled by the test: liveness and service levels depend on it.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });

        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            Dictionary<string, string?> settings = new()
            {
                ["ConnectionStrings:AlarmHub"] = _postgres.GetConnectionString()
            };

            // Subclasses tighten specific limits; the default keeps the production values.
            ApplyExtraSettings(settings);

            configuration.AddInMemoryCollection(settings);
        });
    }

    /// <summary>Adds or overrides settings for a subclass, for example a smaller rate limit.</summary>
    /// <param name="settings">Settings about to be handed to the host.</param>
    protected virtual void ApplyExtraSettings(Dictionary<string, string?> settings)
    {
    }

    /// <summary>Runs an action with a scoped DbContext, used by assertions.</summary>
    /// <param name="action">Work to perform.</param>
    public async Task WithDbContextAsync(Func<AlarmHubDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        AlarmHubDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmHubDbContext>();
        await action(dbContext);
    }
}

