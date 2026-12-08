using AlarmHub.Contracts.Incidents;
using AlarmHub.Processing.Domain;
using AlarmHub.Processing.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Boots the processing service against a throwaway PostgreSQL container.
/// </summary>
/// <remarks>
/// The broker is intentionally not configured: the metrics endpoint reads stored incidents, and the
/// consumer tests would need a Service Bus emulator for no extra coverage here.
/// </remarks>
public sealed class ProcessingFactory : WebApplicationFactory<Incident>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_processing")
        .WithUsername("alarm")
        .WithPassword("alarm")
        .Build();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // Migrations run from the pipeline in production, so the test host applies them explicitly.
        using IServiceScope scope = Services.CreateScope();
        ProcessingDbContext dbContext = scope.ServiceProvider.GetRequiredService<ProcessingDbContext>();
        await dbContext.Database.MigrateAsync();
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
                ["ConnectionStrings:Processing"] = _postgres.GetConnectionString()
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
        });
    }

    /// <summary>Stores an incident with the supplied lifecycle timestamps.</summary>
    /// <param name="severity">Severity assigned by the rules engine.</param>
    /// <param name="openedAt">Moment the incident opened.</param>
    /// <param name="acknowledgedAfter">How long until an operator acknowledged it, if at all.</param>
    /// <param name="closedAfter">How long until it was closed, if at all.</param>
    /// <param name="siteId">Owning site; random when omitted.</param>
    public async Task SeedIncidentAsync(
        IncidentSeverity severity,
        DateTimeOffset openedAt,
        TimeSpan? acknowledgedAfter = null,
        TimeSpan? closedAfter = null,
        Guid? siteId = null)
    {
        Incident incident = Incident.Open(
            siteId ?? Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            severity,
            "Alarm triggered (zone 1)",
            openedAt);

        if (acknowledgedAfter is { } acknowledgeDelay)
        {
            incident.Acknowledge(openedAt + acknowledgeDelay);
        }

        if (closedAfter is { } closeDelay)
        {
            incident.Close(openedAt + closeDelay);
        }

        await WithDbContextAsync(async dbContext =>
        {
            dbContext.Incidents.Add(incident);
            await dbContext.SaveChangesAsync();
        });
    }

    /// <summary>Clears incidents so each test starts from a known state.</summary>
    public async Task ResetAsync() =>
        await WithDbContextAsync(async dbContext =>
        {
            dbContext.Incidents.RemoveRange(dbContext.Incidents);
            await dbContext.SaveChangesAsync();
        });

    /// <summary>Runs an action with a scoped DbContext, used by assertions.</summary>
    /// <param name="action">Work to perform.</param>
    public async Task WithDbContextAsync(Func<ProcessingDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        ProcessingDbContext dbContext = scope.ServiceProvider.GetRequiredService<ProcessingDbContext>();
        await action(dbContext);
    }
}
