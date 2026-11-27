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
        int take = 50)
    {
        // Take is clamped: the console never needs thousands of rows and the API stays predictable.
        int limit = Math.Clamp(take, 1, 200);

        IQueryable<Incident> query = dbContext.Incidents.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse(status, ignoreCase: true, out IncidentStatus parsed))
        {
            query = query.Where(incident => incident.Status == parsed);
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
    /// Builds the incident timeline from the aggregate timestamps.
    /// </summary>
    /// <remarks>
    /// The trigger, the opening and the acknowledgement are the three facts the automation console
    /// shows today. When the processing pipeline starts persisting raw device events, they are added
    /// here without changing the response contract.
    /// </remarks>
    private static async Task<Results<Ok<IReadOnlyCollection<TimelineEntry>>, NotFound>> TimelineAsync(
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

    /// <summary>One entry of the incident timeline.</summary>
    internal sealed record TimelineEntry(DateTimeOffset At, string Kind, string Description);
}
