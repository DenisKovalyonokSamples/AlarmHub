using AlarmHub.Api.Domain.Customers;
using AlarmHub.Api.Domain.Panels;
using AlarmHub.Api.Infrastructure.Incidents;
using AlarmHub.Api.Infrastructure.Persistence;
using AlarmHub.Contracts.Panels;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace AlarmHub.Api.Endpoints;

/// <summary>
/// Customer self-service endpoints used by the portal.
/// </summary>
/// <remarks>
/// The portal is a separate audience: it authenticates with the <c>portal.read</c> and
/// <c>portal.write</c> scopes and is scoped to one customer, resolved from the e-mail claim of the
/// signed-in user. Every query is filtered by that customer, so a portal token cannot read another
/// customer's sites even if it guesses an identifier.
/// </remarks>
internal static class PortalEndpoints
{
    /// <summary>Registers the <c>/portal</c> route group.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapPortalEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/portal")
            .WithTags("Portal")
            .RequireAuthorization("portal.read");

        group.MapGet("/panels", ListPanelsAsync)
            .WithName("ListPortalPanels")
            .WithSummary("Lists the panels owned by the signed-in customer");

        group.MapGet("/incidents", ListIncidentsAsync)
            .WithName("ListPortalIncidents")
            .WithSummary("Lists the incident history of the customer's sites");

        group.MapGet("/incidents/{incidentId:guid}/timeline", GetIncidentTimelineAsync)
            .WithName("GetPortalIncidentTimeline")
            .WithSummary("Returns the timeline of one of the customer's incidents");

        group.MapPost("/panels/{panelId:guid}/arm", (Guid panelId, ClaimsPrincipal user, AlarmHubDbContext db, TimeProvider clock, CancellationToken ct) =>
                SetArmedStateAsync(panelId, PanelArmedState.Armed, user, db, clock, ct))
            .WithName("ArmPortalPanel")
            .WithSummary("Arms one of the customer's panels")
            .RequireAuthorization("portal.write");

        group.MapPost("/panels/{panelId:guid}/disarm", (Guid panelId, ClaimsPrincipal user, AlarmHubDbContext db, TimeProvider clock, CancellationToken ct) =>
                SetArmedStateAsync(panelId, PanelArmedState.Disarmed, user, db, clock, ct))
            .WithName("DisarmPortalPanel")
            .WithSummary("Disarms one of the customer's panels")
            .RequireAuthorization("portal.write");

        return app;
    }

    /// <summary>Lists the incident history of the customer's sites, newest first.</summary>
    private static async Task<Results<Ok<IReadOnlyCollection<IncidentSummary>>, ProblemHttpResult>> ListIncidentsAsync(
        ClaimsPrincipal user,
        AlarmHubDbContext dbContext,
        IIncidentDirectory incidentDirectory,
        CancellationToken cancellationToken)
    {
        Guid? customerId = await ResolveCustomerIdAsync(user, dbContext, cancellationToken);

        if (customerId is null)
        {
            return TypedResults.Problem(
                "No customer is linked to this account.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        List<Guid> siteIds = await dbContext.Sites
            .AsNoTracking()
            .Where(site => site.CustomerId == customerId)
            .Select(site => site.Id)
            .ToListAsync(cancellationToken);

        IReadOnlyCollection<IncidentSummary> incidents =
            await incidentDirectory.ListForSitesAsync(siteIds, take: 20, cancellationToken);

        return TypedResults.Ok(incidents);
    }

    /// <summary>
    /// Returns the timeline of one incident, but only when it happened at one of the customer's sites.
    /// </summary>
    /// <remarks>
    /// The ownership check and the lookup share one 404: an incident of another customer must be
    /// indistinguishable from one that does not exist.
    /// </remarks>
    private static async Task<Results<Ok<IReadOnlyCollection<IncidentTimelineEntry>>, NotFound, ProblemHttpResult>> GetIncidentTimelineAsync(
        Guid incidentId,
        ClaimsPrincipal user,
        AlarmHubDbContext dbContext,
        IIncidentDirectory incidentDirectory,
        CancellationToken cancellationToken)
    {
        Guid? customerId = await ResolveCustomerIdAsync(user, dbContext, cancellationToken);

        if (customerId is null)
        {
            return TypedResults.Problem(
                "No customer is linked to this account.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        IncidentSummary? incident = await incidentDirectory.GetAsync(incidentId, cancellationToken);

        if (incident is null)
        {
            return TypedResults.NotFound();
        }

        bool ownsIncident = await dbContext.Sites
            .AsNoTracking()
            .AnyAsync(
                site => site.Id == incident.SiteId && site.CustomerId == customerId,
                cancellationToken);

        if (!ownsIncident)
        {
            return TypedResults.NotFound();
        }

        IReadOnlyCollection<IncidentTimelineEntry> timeline =
            await incidentDirectory.GetTimelineAsync(incidentId, cancellationToken);

        return TypedResults.Ok(timeline);
    }

    /// <summary>Lists the panels of the signed-in customer with their site.</summary>
    private static async Task<Results<Ok<IReadOnlyCollection<PortalPanelResponse>>, ProblemHttpResult>> ListPanelsAsync(
        ClaimsPrincipal user,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Guid? customerId = await ResolveCustomerIdAsync(user, dbContext, cancellationToken);

        if (customerId is null)
        {
            return TypedResults.Problem(
                "No customer is linked to this account.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        List<PortalPanelResponse> panels = await dbContext.Panels
            .AsNoTracking()
            .Where(panel => dbContext.Sites
                .Any(site => site.Id == panel.SiteId && site.CustomerId == customerId))
            .Join(
                dbContext.Sites,
                panel => panel.SiteId,
                site => site.Id,
                (panel, site) => new { panel, site })
            .OrderBy(row => row.site.Name)
            .ThenBy(row => row.panel.SerialNumber)
            .Select(row => new PortalPanelResponse(
                row.panel.Id,
                row.panel.SerialNumber,
                row.panel.Model,
                row.panel.Status.ToString(),
                row.panel.ArmedState.ToString(),
                row.panel.ArmedStateChangedAt,
                row.site.Name,
                row.site.Address.Street))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<PortalPanelResponse>>(panels);
    }

    /// <summary>Arms or disarms a panel that belongs to the signed-in customer.</summary>
    private static async Task<Results<Ok<PortalPanelResponse>, NotFound, ProblemHttpResult>> SetArmedStateAsync(
        Guid panelId,
        PanelArmedState state,
        ClaimsPrincipal user,
        AlarmHubDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        Guid? customerId = await ResolveCustomerIdAsync(user, dbContext, cancellationToken);

        if (customerId is null)
        {
            return TypedResults.Problem(
                "No customer is linked to this account.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        // The ownership check is part of the lookup: a panel of another customer is indistinguishable
        // from a panel that does not exist.
        var row = await dbContext.Panels
            .Where(panel => panel.Id == panelId && dbContext.Sites
                .Any(site => site.Id == panel.SiteId && site.CustomerId == customerId))
            .Join(
                dbContext.Sites,
                panel => panel.SiteId,
                site => site.Id,
                (panel, site) => new { Panel = panel, Site = site })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return TypedResults.NotFound();
        }

        row.Panel.SetArmedState(state, timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new PortalPanelResponse(
            row.Panel.Id,
            row.Panel.SerialNumber,
            row.Panel.Model,
            row.Panel.Status.ToString(),
            row.Panel.ArmedState.ToString(),
            row.Panel.ArmedStateChangedAt,
            row.Site.Name,
            row.Site.Address.Street));
    }

    /// <summary>
    /// Maps the signed-in account to a customer through the e-mail address.
    /// </summary>
    /// <remarks>
    /// A production portal keeps an explicit user-to-customer table; for this milestone the customer
    /// contact address is the identity, which is enough to prove the authorization boundary.
    /// </remarks>
    private static async Task<Guid?> ResolveCustomerIdAsync(
        ClaimsPrincipal user,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        string? email = user.FindFirstValue(ClaimTypes.Email) ?? user.FindFirstValue("email");

        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        return await dbContext.Customers
            .AsNoTracking()
            .Where(customer => customer.Email == email)
            .Select(customer => (Guid?)customer.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>Panel row shown in the portal.</summary>
    /// <param name="Id">Panel identifier.</param>
    /// <param name="SerialNumber">Manufacturer serial number.</param>
    /// <param name="Model">Hardware model.</param>
    /// <param name="Status">Connectivity state.</param>
    /// <param name="ArmedState">Arming state.</param>
    /// <param name="ArmedStateChangedAt">Moment the arming state changed.</param>
    /// <param name="SiteName">Site the panel protects.</param>
    /// <param name="Street">Street of the site.</param>
    internal sealed record PortalPanelResponse(
        Guid Id,
        string SerialNumber,
        string Model,
        string Status,
        string ArmedState,
        DateTimeOffset? ArmedStateChangedAt,
        string SiteName,
        string Street);
}
