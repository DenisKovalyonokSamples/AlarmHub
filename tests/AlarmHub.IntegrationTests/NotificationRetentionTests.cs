using AlarmHub.Notifications.Domain;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.Notifications.Infrastructure.Retention;
using AlarmHub.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AlarmHub.IntegrationTests;

/// <summary>
/// Notification retention: sent history expires, failed rows stay until somebody looks at them.
/// </summary>
public sealed class NotificationRetentionTests(NotificationsFactory factory) : IClassFixture<NotificationsFactory>
{
    /// <summary>Only the sent record outside the window is removed.</summary>
    [Fact]
    public async Task Sweep_RemovesOnlyExpiredSentNotifications()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await factory.WithDbContextAsync(async dbContext =>
        {
            NotificationRecord expired = NotificationRecord.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestSettings.DefaultRecipient,
                "[Alarm] Expired");
            expired.MarkSent(now.AddDays(-400));

            NotificationRecord recent = NotificationRecord.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestSettings.DefaultRecipient,
                "[Alarm] Recent");
            recent.MarkSent(now.AddDays(-10));

            NotificationRecord failed = NotificationRecord.Create(
                Guid.NewGuid(),
                Guid.NewGuid(),
                TestSettings.DefaultRecipient,
                "[Alarm] Failed");
            failed.RegisterFailure("provider timeout");

            dbContext.Notifications.AddRange(expired, recent, failed);
            await dbContext.SaveChangesAsync();
        });

        using IServiceScope scope = factory.Services.CreateScope();
        NotificationRetentionSweeper sweeper =
            scope.ServiceProvider.GetRequiredService<NotificationRetentionSweeper>();

        int deleted = await sweeper.SweepAsync(CancellationToken.None);

        Assert.Equal(1, deleted);

        await factory.WithDbContextAsync(async dbContext =>
        {
            List<NotificationRecord> remaining = await dbContext.Notifications.AsNoTracking().ToListAsync();

            Assert.Equal(2, remaining.Count);
            Assert.Contains(remaining, record => record.Status == NotificationStatus.Sent);
            Assert.Contains(remaining, record => record.Status == NotificationStatus.Failed);
        });
    }
}
