using System.Net.Http.Json;

namespace AlarmHub.Notifications.Infrastructure;

/// <summary>
/// Reads the alert contacts of a site from the core API.
/// </summary>
/// <remarks>
/// Contacts are owned by the API, so the notification service asks for them at send time instead of
/// keeping a copy that would drift the moment a customer edits the list. When the API is unreachable
/// the caller falls back to the operations inbox rather than dropping the alert.
/// </remarks>
public interface ISiteContactDirectory
{
    /// <summary>Returns the distinct e-mail addresses configured for a site.</summary>
    /// <param name="siteId">Site identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyCollection<string>> GetEmailsAsync(Guid siteId, CancellationToken cancellationToken);
}

/// <summary>HTTP implementation of <see cref="ISiteContactDirectory"/>.</summary>
/// <param name="httpClient">Client configured with the API base address.</param>
/// <param name="logger">Logger used when the directory cannot be read.</param>
public sealed partial class HttpSiteContactDirectory(HttpClient httpClient, ILogger<HttpSiteContactDirectory> logger)
    : ISiteContactDirectory
{
    /// <inheritdoc />
    public async Task<IReadOnlyCollection<string>> GetEmailsAsync(Guid siteId, CancellationToken cancellationToken)
    {
        try
        {
            ContactPayload[]? payload = await httpClient.GetFromJsonAsync<ContactPayload[]>(
                $"/internal/sites/{siteId}/contacts",
                cancellationToken);

            if (payload is null)
            {
                return [];
            }

            return payload
                .Select(contact => contact.Email)
                .Where(email => !string.IsNullOrWhiteSpace(email))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            // The alert matters more than the address book: log it and let the caller use the fallback.
            LogDirectoryUnavailable(logger, siteId, exception);
            return [];
        }
    }

    /// <summary>Contact row as serialised by the API.</summary>
    private sealed record ContactPayload(Guid Id, string Name, string Email);

    [LoggerMessage(EventId = 4101, Level = LogLevel.Warning,
        Message = "Contact directory unavailable for site {SiteId}; using the fallback recipient.")]
    private static partial void LogDirectoryUnavailable(ILogger logger, Guid siteId, Exception exception);
}
