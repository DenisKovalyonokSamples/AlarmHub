using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AlarmHub.Api.Infrastructure.Persistence;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The tooling must not boot the real host: the API requires an identity authority and the workers
/// require a Service Bus connection. A dedicated factory keeps migrations independent of runtime
/// configuration while using the same provider and options.
/// </remarks>
public sealed class AlarmHubDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AlarmHubDbContext>
{
    /// <inheritdoc />
    public AlarmHubDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<AlarmHubDbContext> options = new DbContextOptionsBuilder<AlarmHubDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=alarmhub_api;Username=alarm;Password=alarm")
            .Options;

        return new AlarmHubDbContext(options);
    }
}
