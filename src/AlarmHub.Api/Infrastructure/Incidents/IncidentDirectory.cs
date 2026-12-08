using System.Net.Http.Json;
using System.Text.Json;

namespace AlarmHub.Api.Infrastructure.Incidents;

/// <summary>
/// Read-only view of the incident service, used by the customer portal.
/// </summary>
/// <remarks>
/// The API owns the customer → site mapping and the processing service owns the incidents. The portal
/// endpoint therefore stays here: the API resolves which sites belong to the signed-in customer and
/// asks processing only for those sites, so the incident service never needs customer knowledge. The
/// call goes to the internal route, which requires no token because the API has already authorized
/// the caller and the route is not exposed publicly.
/// </remarks>
public interface IIncidentDirectory
{
    /// <summary>
    /// Lists incidents for the supplied sites, newest first.
    /// </summary>
    /// <param name="siteIds">Sites the caller may see.</param>
    /// <param name="take">Maximum number of rows.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyCollection<IncidentSummary>> ListForSitesAsync(
        IReadOnlyCollection<Guid> siteIds,
        int take,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns one incident, or null when it does not exist.
    /// </summary>
    /// <param name="incidentId">Incident identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IncidentSummary?> GetAsync(Guid incidentId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the timeline of one incident, oldest first.
    /// </summary>
    /// <param name="incidentId">Incident identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<IReadOnlyCollection<IncidentTimelineEntry>> GetTimelineAsync(
        Guid incidentId,
        CancellationToken cancellationToken);
}

/// <summary>One entry of an incident timeline.</summary>
/// <param name="At">Moment of the event.</param>
/// <param name="Kind">Machine-readable kind (device-event, opened, acknowledged, closed).</param>
/// <param name="Description">Operator-facing description.</param>
public sealed record IncidentTimelineEntry(DateTimeOffset At, string Kind, string Description);

/// <summary>Incident row shown to a customer.</summary>
/// <param name="Id">Incident identifier.</param>
/// <param name="SiteId">Site the incident happened at.</param>
/// <param name="Severity">Severity assigned by the rules engine.</param>
/// <param name="Status">Lifecycle state.</param>
/// <param name="Title">Headline.</param>
/// <param name="OpenedAt">Moment the incident opened.</param>
/// <param name="ClosedAt">Moment it was closed, if it was.</param>
public sealed record IncidentSummary(
    Guid Id,
    Guid SiteId,
    string Severity,
    string Status,
    string Title,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);

/// <summary>
/// HTTP implementation of <see cref="IIncidentDirectory"/>.
/// </summary>
/// <param name="httpClient">Client configured with the processing base address.</param>
public sealed class HttpIncidentDirectory(HttpClient httpClient) : IIncidentDirectory
{
    /// <inheritdoc />
    public async Task<IReadOnlyCollection<IncidentSummary>> ListForSitesAsync(
        IReadOnlyCollection<Guid> siteIds,
        int take,
        CancellationToken cancellationToken)
    {
        if (siteIds.Count == 0)
        {
            // Nothing to ask for: the customer has no sites, so the portal shows an empty history.
            return [];
        }

        string query = string.Join("&", siteIds.Select(id => $"siteIds={id}"));
        string url = $"/internal/incidents?{query}&take={take}";

        using HttpResponseMessage response = await httpClient.GetAsync(url, cancellationToken);
        response.EnsureSuccessStatusCode();

        IncidentPayload[]? payload = await response.Content
            .ReadFromJsonAsync<IncidentPayload[]>(cancellationToken);

        if (payload is null)
        {
            return [];
        }

        return payload
            .Select(item => new IncidentSummary(
                item.Id,
                item.SiteId,
                item.Severity,
                item.Status,
                item.Title,
                item.OpenedAt,
                item.ClosedAt))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<IncidentSummary?> GetAsync(Guid incidentId, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient.GetAsync($"/internal/incidents/{incidentId}", cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();

        IncidentPayload? payload = await response.Content.ReadFromJsonAsync<IncidentPayload>(cancellationToken);

        return payload is null
            ? null
            : new IncidentSummary(
                payload.Id,
                payload.SiteId,
                payload.Severity,
                payload.Status,
                payload.Title,
                payload.OpenedAt,
                payload.ClosedAt);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyCollection<IncidentTimelineEntry>> GetTimelineAsync(
        Guid incidentId,
        CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await httpClient
            .GetAsync($"/internal/incidents/{incidentId}/timeline", cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return [];
        }

        response.EnsureSuccessStatusCode();

        TimelinePayload[]? payload = await response.Content
            .ReadFromJsonAsync<TimelinePayload[]>(cancellationToken);

        return payload is null
            ? []
            : payload.Select(item => new IncidentTimelineEntry(item.At, item.Kind, item.Description)).ToList();
    }

    /// <summary>Timeline entry as serialised by the processing service.</summary>
    private sealed record TimelinePayload(DateTimeOffset At, string Kind, string Description);

    /// <summary>Shape returned by the processing service.</summary>
    private sealed record IncidentPayload(
        Guid Id,
        Guid SiteId,
        Guid PanelId,
        Guid TriggerEventId,
        string Severity,
        string Status,
        string Title,
        DateTimeOffset OpenedAt,
        DateTimeOffset? AcknowledgedAt,
        DateTimeOffset? ClosedAt);
}
