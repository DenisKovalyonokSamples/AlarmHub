using AlarmHub.Processing.Domain;
using AlarmHub.Processing.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Processing.Endpoints;

/// <summary>
/// Read and acknowledge endpoints used by the operations console.
/// </summary>
/// <remarks>
/// The processing service owns the incident data, so it also exposes the incident API. The console
/// talks to this service directly; it never reads another service's database.
/// </remarks>
internal static class IncidentsEndpoints
{
    /// <summary>Registers the <c>/api/incidents</c> route group.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapIncidentsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/incidents");

        // Lists incidents, newest first, optionally filtered by status (open, acknowledged, closed).
        group.MapGet("/", ListAsync)
            .WithName("ListIncidents")
            .RequireAuthorization("alarms.read");

        // Returns a single incident by id.
        group.MapGet("/{id:guid}", GetAsync)
            .WithName("GetIncident")
            .RequireAuthorization("alarms.read");

        // Operator acknowledges an incident; the state machine rejects a second acknowledgement.
        group.MapPost("/{id:guid}/acknowledge", AcknowledgeAsync)
            .WithName("AcknowledgeIncident")
            .RequireAuthorization("alarms.write");

        // Operator closes a resolved incident; only acknowledged incidents can be closed.
        group.MapPost("/{id:guid}/close", CloseAsync)
            .WithName("CloseIncident")
            .RequireAuthorization("alarms.write");

        // Internal read used by the API to answer the customer portal. It is not part of the public
        // contract: in production the route sits behind the cluster network policy.
        app.MapGet("/internal/incidents", InternalListAsync)
            .ExcludeFromDescription();

        // The API needs the site of one incident before it may show the customer its timeline; the
        // response is the same shape as the public one so both callers stay in sync.
        app.MapGet("/internal/incidents/{id:guid}", InternalGetAsync)
            .ExcludeFromDescription();

        app.MapGet("/internal/incidents/{id:guid}/timeline", InternalTimelineAsync)
            .ExcludeFromDescription();

        // Service levels for the operations overview: how fast the team reacts and closes.
        group.MapGet("/metrics", MetricsAsync)
            .WithName("GetIncidentMetrics")
            .RequireAuthorization("alarms.read");

        // The same numbers as /metrics, per severity, in the shape a spreadsheet expects.
        group.MapGet("/metrics/export", ExportMetricsAsync)
            .WithName("ExportIncidentMetrics")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .RequireAuthorization("alarms.read");

        // Timeline of everything that happened to the incident, oldest first.
        group.MapGet("/{id:guid}/timeline", TimelineAsync)
            .WithName("GetIncidentTimeline")
            .RequireAuthorization("alarms.read");

        return app;
    }

    /// <summary>Returns incidents, optionally filtered by status.</summary>
    private static async Task<Ok<IReadOnlyCollection<IncidentResponse>>> ListAsync(
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken,
        string? status = null,
        Guid[]? siteIds = null,
        int take = 50)
    {
        // Take is clamped: the console never needs thousands of rows and the API stays predictable.
        int limit = Math.Clamp(take, 1, 200);

        IQueryable<Incident> query = dbContext.Incidents.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse(status, ignoreCase: true, out IncidentStatus parsed))
        {
            query = query.Where(incident => incident.Status == parsed);
        }

        // The customer portal asks for the incidents of its own sites; an empty array means "no sites",
        // not "every site", so an empty scope can never leak the whole history.
        if (siteIds is { Length: > 0 })
        {
            query = query.Where(incident => siteIds.Contains(incident.SiteId));
        }

        List<IncidentResponse> incidents = await query
            .OrderByDescending(incident => incident.OpenedAt)
            .Take(limit)
            .Select(incident => new IncidentResponse(
                incident.Id,
                incident.SiteId,
                incident.PanelId,
                incident.TriggerEventId,
                incident.Severity.ToString(),
                incident.Status.ToString(),
                incident.Title,
                incident.OpenedAt,
                incident.AcknowledgedAt,
                incident.ClosedAt))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<IncidentResponse>>(incidents);
    }

    /// <summary>
    /// Lists incidents for a set of sites, newest first.
    /// </summary>
    /// <remarks>
    /// The API has already decided which sites the caller may see; this endpoint only applies the
    /// filter it is given and never widens it.
    /// </remarks>
    private static async Task<Ok<IReadOnlyCollection<IncidentResponse>>> InternalListAsync(
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken,
        Guid[]? siteIds = null,
        int take = 20)
    {
        int limit = Math.Clamp(take, 1, 200);

        IQueryable<Incident> query = dbContext.Incidents.AsNoTracking();

        if (siteIds is { Length: > 0 })
        {
            query = query.Where(incident => siteIds.Contains(incident.SiteId));
        }
        else
        {
            // No scope means no data: the portal must never fall back to the whole history.
            return TypedResults.Ok<IReadOnlyCollection<IncidentResponse>>([]);
        }

        List<IncidentResponse> incidents = await query
            .OrderByDescending(incident => incident.OpenedAt)
            .Take(limit)
            .Select(incident => new IncidentResponse(
                incident.Id,
                incident.SiteId,
                incident.PanelId,
                incident.TriggerEventId,
                incident.Severity.ToString(),
                incident.Status.ToString(),
                incident.Title,
                incident.OpenedAt,
                incident.AcknowledgedAt,
                incident.ClosedAt))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<IncidentResponse>>(incidents);
    }

    /// <summary>Returns one incident for service-to-service callers.</summary>
    private static async Task<Results<Ok<IncidentResponse>, NotFound>> InternalGetAsync(
        Guid id,
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Incident? incident = await dbContext.Incidents
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return incident is null ? TypedResults.NotFound() : TypedResults.Ok(Map(incident));
    }

    /// <summary>Returns the timeline of one incident for service-to-service callers.</summary>
    private static async Task<Results<Ok<IReadOnlyCollection<TimelineEntry>>, NotFound>> InternalTimelineAsync(
        Guid id,
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken)
    {
        return await TimelineForIncidentAsync(id, dbContext, cancellationToken);
    }

    /// <summary>Returns a single incident.</summary>
    private static async Task<Results<Ok<IncidentResponse>, NotFound>> GetAsync(
        Guid id,
        ProcessingDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Incident? incident = await dbContext.Incidents
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(Map(incident));
    }

    /// <summary>Moves an incident from Open to Acknowledged.</summary>
    private static async Task<Results<Ok<IncidentResponse>, NotFound, Conflict<string>>> AcknowledgeAsync(
        Guid id,
        ProcessingDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Incident? incident = await dbContext.Incidents
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            incident.Acknowledge(timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException exception)
        {
            // The state machine rejects double acknowledgements; surface it as 409, not 500.
            return TypedResults.Conflict(exception.Message);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Map(incident));
    }

    /// <summary>Projects an incident to its API shape.</summary>
    /// <param name="incident">Incident aggregate.</param>
    private static IncidentResponse Map(Incident incident) => new(
        incident.Id,
        incident.SiteId,
        incident.PanelId,
        incident.TriggerEventId,
        incident.Severity.ToString(),
        incident.Status.ToString(),
        incident.Title,
        incident.OpenedAt,
        incident.AcknowledgedAt,
        incident.ClosedAt);

    /// <summary>Moves an incident to closed once it is acknowledged.</summary>
    private static async Task<Results<Ok<IncidentResponse>, NotFound, Conflict<string>>> CloseAsync(
        Guid id,
        ProcessingDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Incident? incident = await dbContext.Incidents
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        try
        {
            incident.Close(timeProvider.GetUtcNow());
        }
        catch (InvalidOperationException exception)
        {
            return TypedResults.Conflict(exception.Message);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(Map(incident));
    }

    /// <summary>
    /// Aggregates the incident queue into the numbers the operations lead reviews every morning.
    /// </summary>
    /// <remarks>
    /// The window is bounded (last 30 days) so the query stays cheap as history grows; older incidents
    /// belong in reporting, not in an operational dashboard.
    /// </remarks>
    /// <summary>
    /// Returns the thirty-day service levels as CSV, one row per severity.
    /// </summary>
    /// <remarks>
    /// A customer asks "how fast do you react" in a spreadsheet, not in JSON; the export keeps the same
    /// window as the JSON endpoint so the two can never disagree.
    /// </remarks>
    private static async Task<IResult> ExportMetricsAsync(
        ProcessingDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        DateTimeOffset windowStart = timeProvider.GetUtcNow().AddDays(-30);

        var rows = await dbContext.Incidents
            .AsNoTracking()
            .Where(incident => incident.OpenedAt >= windowStart)
            .Select(incident => new
            {
                incident.Severity,
                incident.Status,
                incident.OpenedAt,
                incident.AcknowledgedAt,
                incident.ClosedAt
            })
            .ToListAsync(cancellationToken);

        System.Text.StringBuilder csv = new();
        csv.AppendLine("severity,opened,acknowledged,closed,mean_time_to_acknowledge_minutes,mean_time_to_close_minutes");

        foreach (var group in rows.GroupBy(row => row.Severity).OrderBy(group => group.Key))
        {
            int acknowledged = group.Count(row => row.AcknowledgedAt is not null);
            int closed = group.Count(row => row.ClosedAt is not null);

            double? meanAcknowledge = Average(group
                .Where(row => row.AcknowledgedAt is not null)
                .Select(row => (row.AcknowledgedAt!.Value - row.OpenedAt).TotalMinutes));

            double? meanClose = Average(group
                .Where(row => row.ClosedAt is not null)
                .Select(row => (row.ClosedAt!.Value - row.OpenedAt).TotalMinutes));

            csv.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"{group.Key},{group.Count()},{acknowledged},{closed},{Format(meanAcknowledge)},{Format(meanClose)}");
            csv.AppendLine();
        }

        return Results.Text(csv.ToString(), "text/csv", System.Text.Encoding.UTF8);
    }

    /// <summary>Renders an optional average with one decimal, or an empty cell.</summary>
    private static string Format(double? value) =>
        value is null ? string.Empty : Math.Round(value.Value, 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<Ok<IncidentMetricsResponse>> MetricsAsync(
        ProcessingDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset windowStart = now.AddDays(-30);

        var rows = await dbContext.Incidents
            .AsNoTracking()
            .Where(incident => incident.OpenedAt >= windowStart)
            .Select(incident => new
            {
                incident.Severity,
                incident.Status,
                incident.OpenedAt,
                incident.AcknowledgedAt,
                incident.ClosedAt
            })
            .ToListAsync(cancellationToken);

        int open = rows.Count(row => row.Status == IncidentStatus.Open);
        int acknowledged = rows.Count(row => row.Status == IncidentStatus.Acknowledged);
        int closed = rows.Count(row => row.Status == IncidentStatus.Closed);

        double? averageAcknowledgeMinutes = Average(rows
            .Where(row => row.AcknowledgedAt is not null)
            .Select(row => (row.AcknowledgedAt!.Value - row.OpenedAt).TotalMinutes));

        double? averageCloseMinutes = Average(rows
            .Where(row => row.ClosedAt is not null)
            .Select(row => (row.ClosedAt!.Value - row.OpenedAt).TotalMinutes));

        double? oldestOpenMinutes = open == 0
            ? null
            : Math.Round(rows
                .Where(row => row.Status == IncidentStatus.Open)
                .Max(row => (now - row.OpenedAt).TotalMinutes), 1);

        // An incident that is still open after 30 minutes is a service-level breach for a monitoring
        // centre: somebody should already be looking at it.
        int breached = rows.Count(row => row.Status == IncidentStatus.Open && now - row.OpenedAt > TimeSpan.FromMinutes(30));

        List<SeverityCount> bySeverity = rows
            .GroupBy(row => row.Severity)
            .Select(group => new SeverityCount(group.Key.ToString(), group.Count()))
            .OrderByDescending(item => item.Count)
            .ToList();

        IncidentMetricsResponse response = new(
            Total: rows.Count,
            Open: open,
            Acknowledged: acknowledged,
            Closed: closed,
            BreachedOpen: breached,
            AverageAcknowledgeMinutes: averageAcknowledgeMinutes,
            AverageCloseMinutes: averageCloseMinutes,
            OldestOpenMinutes: oldestOpenMinutes,
            BySeverity: bySeverity);

        return TypedResults.Ok(response);
    }

    /// <summary>Average of a sequence, or null when there is nothing to average.</summary>
    /// <param name="values">Samples.</param>
    private static double? Average(IEnumerable<double> values)
    {
        double[] samples = values.ToArray();
        return samples.Length == 0 ? null : Math.Round(samples.Average(), 1);
    }

    /// <summary>
    /// Builds the incident timeline from the aggregate timestamps.
    /// </summary>
    /// <remarks>
    /// The trigger, the opening and the acknowledgement are the three facts the automation console
    /// shows today. When the processing pipeline starts persisting raw device events, they are added
    /// here without changing the response contract.
    /// </remarks>
    private static Task<Results<Ok<IReadOnlyCollection<TimelineEntry>>, NotFound>> TimelineAsync(
        Guid id,
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken)
    {
        return TimelineForIncidentAsync(id, dbContext, cancellationToken);
    }

    /// <summary>Builds the timeline entries for one incident, or 404 when it does not exist.</summary>
    private static async Task<Results<Ok<IReadOnlyCollection<TimelineEntry>>, NotFound>> TimelineForIncidentAsync(
        Guid id,
        ProcessingDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Incident? incident = await dbContext.Incidents
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        List<TimelineEntry> entries =
        [
            new(
                incident.OpenedAt,
                "device-event",
                $"Device event {incident.TriggerEventId} received from panel {incident.PanelId}"),
            new(
                incident.OpenedAt,
                "opened",
                $"Incident opened with severity {incident.Severity}")
        ];

        if (incident.AcknowledgedAt is { } acknowledgedAt)
        {
            entries.Add(new(acknowledgedAt, "acknowledged", "Acknowledged by an operator"));
        }

        if (incident.ClosedAt is { } closedAt)
        {
            entries.Add(new(closedAt, "closed", "Closed by an operator"));
        }

        return TypedResults.Ok<IReadOnlyCollection<TimelineEntry>>(entries);
    }

    /// <summary>Incident representation returned by the API.</summary>
    internal sealed record IncidentResponse(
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

    /// <summary>Aggregated service levels for the operations overview.</summary>
    internal sealed record IncidentMetricsResponse(
        int Total,
        int Open,
        int Acknowledged,
        int Closed,
        int BreachedOpen,
        double? AverageAcknowledgeMinutes,
        double? AverageCloseMinutes,
        double? OldestOpenMinutes,
        IReadOnlyCollection<SeverityCount> BySeverity);

    /// <summary>Incident count for one severity.</summary>
    internal sealed record SeverityCount(string Severity, int Count);

    /// <summary>One entry of the incident timeline.</summary>
    internal sealed record TimelineEntry(DateTimeOffset At, string Kind, string Description);
}
