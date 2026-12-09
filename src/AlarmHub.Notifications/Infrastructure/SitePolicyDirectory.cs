using System.Net.Http.Json;
using AlarmHub.Notifications.Domain;

namespace AlarmHub.Notifications.Infrastructure;

/// <summary>
/// What the notification service needs to know about a site before it decides who to wake.
/// </summary>
/// <param name="Contacts">Addresses the customer configured, empty when nobody is configured.</param>
/// <param name="QuietHours">Window during which only alarm-severity incidents may wake the contacts.</param>
/// <param name="TimeZoneId">IANA time zone of the site, used to evaluate the window.</param>
public sealed record SiteNotificationPolicy(
    IReadOnlyCollection<string> Contacts,
    QuietHoursWindow? QuietHours,
    string TimeZoneId);

/// <summary>
/// Reads the notification policy of a site from the core API.
/// </summary>
/// <remarks>
/// Contacts and quiet hours are owned by the API, so the service asks for them at send time instead of
/// keeping a copy that would drift the moment a customer edits them. When the API is unreachable the
/// caller falls back to the operations inbox rather than dropping the alert.
/// </remarks>
public interface ISitePolicyDirectory
{
    /// <summary>Returns the policy for a site, or an empty one when it cannot be read.</summary>
    /// <param name="siteId">Site identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<SiteNotificationPolicy> GetPolicyAsync(Guid siteId, CancellationToken cancellationToken);
}

/// <summary>HTTP implementation of <see cref="ISitePolicyDirectory"/>.</summary>
/// <param name="httpClient">Client configured with the API base address.</param>
/// <param name="logger">Logger used when the policy cannot be read.</param>
public sealed partial class HttpSitePolicyDirectory(HttpClient httpClient, ILogger<HttpSitePolicyDirectory> logger)
    : ISitePolicyDirectory
{
    /// <inheritdoc />
    public async Task<SiteNotificationPolicy> GetPolicyAsync(Guid siteId, CancellationToken cancellationToken)
    {
        try
        {
            PolicyPayload? payload = await httpClient.GetFromJsonAsync<PolicyPayload>(
                $"/internal/sites/{siteId}/notification-policy",
                cancellationToken);

            if (payload is null)
            {
                return Empty;
            }

            IReadOnlyCollection<string> contacts = (payload.Contacts ?? [])
                .Select(contact => contact.Email)
                .Where(email => !string.IsNullOrWhiteSpace(email))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            QuietHoursWindow? quietHours = payload.QuietHours is null
                ? null
                : new QuietHoursWindow(payload.QuietHours.Start, payload.QuietHours.End);

            return new SiteNotificationPolicy(contacts, quietHours, payload.TimeZoneId ?? "UTC");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // The alert matters more than the address book: log it and let the caller use the fallback.
            LogPolicyUnavailable(logger, siteId, exception);
            return Empty;
        }
    }

    private static SiteNotificationPolicy Empty => new([], null, "UTC");

    /// <summary>Payload returned by the API.</summary>
    private sealed record PolicyPayload(
        ContactPayload[]? Contacts,
        QuietHoursPayload? QuietHours,
        string? TimeZoneId);

    /// <summary>Contact row returned by the API.</summary>
    private sealed record ContactPayload(Guid Id, string Name, string Email);

    /// <summary>Quiet-hours window returned by the API.</summary>
    private sealed record QuietHoursPayload(TimeOnly Start, TimeOnly End);

    [LoggerMessage(EventId = 4102, Level = LogLevel.Warning,
        Message = "Notification policy unavailable for site {SiteId}; using the fallback recipient.")]
    private static partial void LogPolicyUnavailable(ILogger logger, Guid siteId, Exception exception);
}
