using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AlarmHub.Identity.Infrastructure;

/// <summary>
/// Design-time factory used by <c>dotnet ef</c>.
/// </summary>
/// <remarks>
/// The tooling must not boot the real host: the API requires an identity authority and the workers
/// require a Service Bus connection. A dedicated factory keeps migrations independent of runtime
/// configuration while using the same provider and options.
/// </remarks>
public sealed class IdentityDbContextDesignTimeFactory : IDesignTimeDbContextFactory<IdentityDbContext>
{
    /// <inheritdoc />
    public IdentityDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<IdentityDbContext> options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=alarmhub_identity;Username=alarm;Password=alarm")
            .Options;

        return new IdentityDbContext(options);
    }
}
