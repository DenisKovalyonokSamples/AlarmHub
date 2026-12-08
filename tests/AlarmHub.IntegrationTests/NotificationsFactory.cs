using AlarmHub.TestSupport;
using AlarmHub.Notifications.Domain;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.Notifications.Notifications;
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
/// Boots the notifications service against a throwaway PostgreSQL container with a fake provider.
/// </summary>
/// <remarks>
/// The sender is replaced so the retry behaviour can be asserted without calling an e-mail provider;
/// the database stays real because the interesting part is the row transition and its constraints.
/// </remarks>
public sealed class NotificationsFactory : WebApplicationFactory<NotificationRecord>, IAsyncLifetime
{
    private readonly RecordingNotificationSender _sender = new();

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("alarmhub_notifications")
        .WithUsername("alarm")
        .WithPassword("alarm")
        .Build();

    /// <summary>Messages the service asked the provider to deliver during the test.</summary>
    public IReadOnlyList<string> DeliveredRecipients => _sender.Recipients;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        // Migrations run from the pipeline in production, so the test host applies them explicitly.
        using IServiceScope scope = Services.CreateScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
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
                ["ConnectionStrings:Notifications"] = _postgres.GetConnectionString()
            });
        });

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });

            services.RemoveAll<INotificationSender>();
            services.AddSingleton<INotificationSender>(_sender);
        });
    }

    /// <summary>Runs an action with a scoped DbContext, used by assertions.</summary>
    /// <param name="action">Work to perform.</param>
    public async Task WithDbContextAsync(Func<NotificationsDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        await action(dbContext);
    }

    /// <summary>Creates a stored notification directly, bypassing the broker.</summary>
    /// <param name="status">Initial delivery state.</param>
    public async Task<Guid> SeedNotificationAsync(NotificationStatus status)
    {
        Guid id = Guid.NewGuid();

        await WithDbContextAsync(async dbContext =>
        {
            NotificationRecord record = NotificationRecord.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestSettings.DefaultRecipient,
                "[Alarm] Tamper detected");

            if (status == NotificationStatus.Failed)
            {
                record.RegisterFailure("provider timeout");
            }

            dbContext.Notifications.Add(record);
            await dbContext.SaveChangesAsync();

            id = record.Id;
        });

        return id;
    }

    /// <summary>Provider stub that records what it was asked to send.</summary>
    private sealed class RecordingNotificationSender : INotificationSender
    {
        public List<string> Recipients { get; } = [];

        public Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            Recipients.Add(recipient);
            return Task.CompletedTask;
        }
    }
}
