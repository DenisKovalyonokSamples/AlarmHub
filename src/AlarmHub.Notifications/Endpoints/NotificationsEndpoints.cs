using AlarmHub.Notifications.Domain;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.Notifications.Notifications;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Notifications.Endpoints;

/// <summary>
/// Delivery history for the operations console.
/// </summary>
/// <remarks>
/// Notifications own their database, so the read API lives next to the consumer instead of being
/// bolted onto the processing service. A missing notification is as interesting as a failed one,
/// which is why the endpoint exposes the delivery status and the last error.
/// </remarks>
internal static class NotificationsEndpoints
{
    /// <summary>Registers the <c>/api/notifications</c> route group.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/notifications");

        group.MapGet("/", ListAsync)
            .WithName("ListNotifications")
            .RequireAuthorization("alarms.read");

        // Support action: redeliver a notification whose provider call failed.
        group.MapPost("/{id:guid}/retry", RetryAsync)
            .WithName("RetryNotification")
            .RequireAuthorization("alarms.write");

        return app;
    }

    /// <summary>Lists delivery attempts, newest first, optionally filtered by status.</summary>
    private static async Task<Ok<IReadOnlyCollection<NotificationResponse>>> ListAsync(
        NotificationsDbContext dbContext,
        CancellationToken cancellationToken,
        string? status = null,
        int take = 50)
    {
        int limit = Math.Clamp(take, 1, 200);

        IQueryable<NotificationRecord> query = dbContext.Notifications.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse(status, ignoreCase: true, out NotificationStatus parsed))
        {
            query = query.Where(notification => notification.Status == parsed);
        }

        List<NotificationResponse> notifications = await query
            .OrderByDescending(notification => notification.SentAt ?? DateTimeOffset.MinValue)
            .Take(limit)
            .Select(notification => new NotificationResponse(
                notification.Id,
                notification.IncidentId,
                notification.SiteId,
                notification.Channel,
                notification.Recipient,
                notification.Subject,
                notification.Status.ToString(),
                notification.Attempts,
                notification.SentAt,
                notification.LastError))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<NotificationResponse>>(notifications);
    }

    /// <summary>
    /// Redelivers a notification through the configured provider.
    /// </summary>
    /// <remarks>
    /// A delivery that already succeeded is rejected with 409: the endpoint exists for the failed
    /// cases support sees, and a double send is worse than a manual follow-up.
    /// </remarks>
    private static async Task<Results<Ok<NotificationResponse>, NotFound, Conflict<string>, ProblemHttpResult>> RetryAsync(
        Guid id,
        NotificationsDbContext dbContext,
        INotificationSender sender,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        NotificationRecord? notification = await dbContext.Notifications
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (notification is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            notification.PrepareRetry();
        }
        catch (InvalidOperationException exception)
        {
            return TypedResults.Conflict(exception.Message);
        }

        try
        {
            await sender.SendAsync(
                notification.Recipient,
                notification.Subject,
                $"Redelivery for incident {notification.IncidentId}.",
                cancellationToken);

            notification.MarkSent(timeProvider.GetUtcNow());
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            notification.RegisterFailure(exception.Message);
            await dbContext.SaveChangesAsync(cancellationToken);

            return TypedResults.Problem(
                "The provider rejected the message; the failure was recorded.",
                statusCode: StatusCodes.Status502BadGateway);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Map(notification));
    }

    /// <summary>Projects a notification row to its API shape.</summary>
    /// <param name="notification">Notification record.</param>
    private static NotificationResponse Map(NotificationRecord notification) => new(
        notification.Id,
        notification.IncidentId,
        notification.SiteId,
        notification.Channel,
        notification.Recipient,
        notification.Subject,
        notification.Status.ToString(),
        notification.Attempts,
        notification.SentAt,
        notification.LastError);

    /// <summary>One delivery attempt as returned by the API.</summary>
    internal sealed record NotificationResponse(
        Guid Id,
        Guid IncidentId,
        Guid SiteId,
        string Channel,
        string Recipient,
        string Subject,
        string Status,
        int Attempts,
        DateTimeOffset? SentAt,
        string? LastError);
}
