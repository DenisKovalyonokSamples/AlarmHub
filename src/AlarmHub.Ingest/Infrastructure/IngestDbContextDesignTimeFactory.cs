using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AlarmHub.Ingest.Infrastructure;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The tooling must not boot the real host: the API requires an identity authority and the workers
/// require a Service Bus connection. A dedicated factory keeps migrations independent of runtime
/// configuration while using the same provider and options.
/// </remarks>
public sealed class IngestDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IngestDbContext>
{
    /// <inheritdoc />
    public IngestDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<IngestDbContext> options = new DbContextOptionsBuilder<IngestDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=alarmhub_ingest;Username=alarm;Password=alarm")
            .Options;

        return new IngestDbContext(options);
    }
}
