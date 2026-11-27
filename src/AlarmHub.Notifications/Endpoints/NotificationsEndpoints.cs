using AlarmHub.Notifications.Domain;
using AlarmHub.Notifications.Infrastructure;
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
