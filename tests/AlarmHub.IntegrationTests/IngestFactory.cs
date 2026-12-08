using AlarmHub.Contracts.Panels;
using AlarmHub.Ingest.Domain;
using AlarmHub.Ingest.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.PostgreSql;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Boots the ingest service with a real database and a stubbed panel directory.
/// </summary>
/// <remarks>
/// The panel directory is replaced because it belongs to the API service: the test verifies ingest
/// behaviour (idempotency, outbox), not the HTTP hop between services.
/// </remarks>
public class IngestFactory : WebApplicationFactory<DeviceEventRecord>, IAsyncLifetime
{
    private readonly AlwaysValidPanelDirectory _directory = new();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_ingest")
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
            Dictionary<string, string?> settings = new()
            {
                ["ConnectionStrings:Ingest"] = _postgres.GetConnectionString()
            };

            // Subclasses tighten specific limits; the default keeps the production values.
            ApplyExtraSettings(settings);

            configuration.AddInMemoryCollection(settings);
        });

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPanelDirectory>();
            services.AddSingleton<IPanelDirectory>(_directory);
        });
    }

    /// <summary>Adds or overrides settings for a subclass, for example a smaller rate limit.</summary>
    /// <param name="settings">Settings about to be handed to the host.</param>
    protected virtual void ApplyExtraSettings(Dictionary<string, string?> settings)
    {
    }

    /// <summary>Panels the ingest service reported as alive during the test.</summary>
    public IReadOnlyList<Guid> Heartbeats => _directory.Heartbeats;

    /// <summary>Arming states the ingest service forwarded during the test.</summary>
    public IReadOnlyList<PanelArmedState> ReportedArmedStates => _directory.ArmedStates;

    /// <summary>Runs an action with a scoped DbContext, used by assertions.</summary>
    /// <param name="action">Work to perform.</param>
    public async Task WithDbContextAsync(Func<IngestDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        IngestDbContext dbContext = scope.ServiceProvider.GetRequiredService<IngestDbContext>();
        await action(dbContext);
    }

    /// <summary>Panel directory stub that accepts every credential and records heartbeats.</summary>
    private sealed class AlwaysValidPanelDirectory : IPanelDirectory
    {
        /// <summary>Panels the ingest service reported as alive, in call order.</summary>
        public List<Guid> Heartbeats { get; } = [];

        public List<PanelArmedState> ArmedStates { get; } = [];

        public Task<bool> VerifyPanelKeyAsync(Guid panelId, string apiKey, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task MarkSeenAsync(Guid panelId, CancellationToken cancellationToken)
        {
            Heartbeats.Add(panelId);
            return Task.CompletedTask;
        }

        public Task ReportArmedStateAsync(Guid panelId, PanelArmedState state, CancellationToken cancellationToken)
        {
            ArmedStates.Add(state);
            return Task.CompletedTask;
        }
    }
}

