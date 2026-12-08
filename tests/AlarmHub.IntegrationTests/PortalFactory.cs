using AlarmHub.TestSupport;
﻿using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Infrastructure.Incidents;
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
/// Boots the API with a customer portal account: the portal scopes and a known e-mail that the API
/// maps to a customer row.
/// </summary>
public sealed class PortalFactory : WebApplicationFactory<Customer>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_api")
        .WithUsername("alarm")
        .WithPassword("alarm")
        .Build();

    /// <summary>Portal account for this factory instance; unique so tests can share a database.</summary>
    public string Email { get; } = TestSettings.Email("portal");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        using IServiceScope scope = Services.CreateScope();
        AlarmHubDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmHubDbContext>();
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
                ["ConnectionStrings:AlarmHub"] = _postgres.GetConnectionString()
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IIncidentDirectory>();
            services.AddSingleton<IIncidentDirectory, StubIncidentDirectory>();

            services.AddAuthentication(PortalTestAuthHandler.SchemeName)
                .AddScheme<PortalAuthOptions, PortalTestAuthHandler>(
                    PortalTestAuthHandler.SchemeName,
                    options => options.Email = Email);
        });
    }

    /// <summary>Runs an action with a scoped DbContext, used by seeding and assertions.</summary>
    /// <param name="action">Work to perform.</param>
    public async Task WithDbContextAsync(Func<AlarmHubDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        AlarmHubDbContext dbContext = scope.ServiceProvider.GetRequiredService<AlarmHubDbContext>();
        await action(dbContext);
    }
}


