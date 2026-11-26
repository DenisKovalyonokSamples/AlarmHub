using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AlarmHub.Processing.Infrastructure;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The tooling must not boot the real host: the API requires an identity authority and the workers
/// require a Service Bus connection. A dedicated factory keeps migrations independent of runtime
/// configuration while using the same provider and options.
/// </remarks>
public sealed class ProcessingDbContextDesignTimeFactory : IDesignTimeDbContextFactory<ProcessingDbContext>
{
    /// <inheritdoc />
    public ProcessingDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<ProcessingDbContext> options = new DbContextOptionsBuilder<ProcessingDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=alarmhub_processing;Username=alarm;Password=alarm")
            .Options;

        return new ProcessingDbContext(options);
    }
}
