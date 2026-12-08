using AlarmHub.Api.Domain.Sites;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Api.Endpoints;

/// <summary>
/// Site endpoints: create a protected location and read its panels.
/// </summary>
internal static class SitesEndpoints
{
    /// <summary>Registers the <c>/api/sites</c> route group.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapSitesEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/sites").WithTags("Sites");

        group.MapPost("/", CreateSiteAsync)
            .WithName("CreateSite")
            .WithSummary("Creates a protected site for an existing customer")
            .Produces<SiteResponse>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .RequireAuthorization("alarms.write");

        group.MapGet("/", ListSitesAsync)
            .WithName("ListSites")
            .WithSummary("Lists sites, optionally limited to one customer")
            .Produces<IReadOnlyCollection<SiteResponse>>()
            .RequireAuthorization("alarms.read");

        group.MapPut("/{siteId:guid}/quiet-hours", SetQuietHoursAsync)
            .WithName("SetSiteQuietHours")
            .WithSummary("Sets the window during which only alarms reach the contacts")
            .Produces<QuietHoursResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem()
            .RequireAuthorization("alarms.write");

        group.MapDelete("/{siteId:guid}/quiet-hours", ClearQuietHoursAsync)
            .WithName("ClearSiteQuietHours")
            .WithSummary("Removes the quiet-hours window")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization("alarms.write");

        group.MapGet("/{id:guid}", GetSiteAsync)
            .WithName("GetSite")
            .WithSummary("Returns a site with its panels")
            .Produces<SiteDetailsResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization("alarms.read");

        return app;
    }

    /// <summary>Creates a site.</summary>
    private static async Task<Results<Created<SiteResponse>, ValidationProblem>> CreateSiteAsync(
        CreateSiteRequest request,
        AlarmHubDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        bool customerExists = await dbContext.Customers
            .AnyAsync(customer => customer.Id == request.CustomerId, cancellationToken);

        if (!customerExists)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["customerId"] = ["Customer does not exist."]
            });
        }

        Address address = new(request.Street, request.City, request.PostalCode, request.CountryCode);

        Site site = Site.Create(
            request.CustomerId,
            request.Name,
            address,
            request.TimeZoneId,
            timeProvider.GetUtcNow());

        dbContext.Sites.Add(site);
        await dbContext.SaveChangesAsync(cancellationToken);

        SiteResponse response = new(
            site.Id,
            site.CustomerId,
            site.Name,
            site.Address.ToString(),
            site.TimeZoneId);

        return TypedResults.Created($"/api/sites/{site.Id}", response);
    }

    /// <summary>Sets the quiet-hours window of a site.</summary>
    private static async Task<Results<Ok<QuietHoursResponse>, NotFound, ValidationProblem>> SetQuietHoursAsync(
        Guid siteId,
        SetQuietHoursRequest request,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Site? site = await dbContext.Sites.SingleOrDefaultAsync(candidate => candidate.Id == siteId, cancellationToken);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        if (!TimeOnly.TryParse(request.Start, out TimeOnly start) || !TimeOnly.TryParse(request.End, out TimeOnly end))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["quietHours"] = ["Start and end must be times such as 23:00 and 07:00."]
            });
        }

        if (start == end)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["quietHours"] = ["A quiet window must have a length."]
            });
        }

        QuietHours quietHours = QuietHours.Create(start, end);
        site.SetQuietHours(quietHours);
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new QuietHoursResponse(quietHours.Start, quietHours.End));
    }

    /// <summary>Removes the quiet-hours window of a site.</summary>
    private static async Task<Results<NoContent, NotFound>> ClearQuietHoursAsync(
        Guid siteId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Site? site = await dbContext.Sites.SingleOrDefaultAsync(candidate => candidate.Id == siteId, cancellationToken);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        site.SetQuietHours(null);
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.NoContent();
    }

    /// <summary>Lists sites, newest first, optionally filtered by customer.</summary>
    /// <param name="dbContext">API database.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="customerId">Optional customer filter.</param>
    /// <param name="take">Maximum number of rows (clamped).</param>
    private static async Task<Ok<IReadOnlyCollection<SiteResponse>>> ListSitesAsync(
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken,
        Guid? customerId = null,
        int take = 50)
    {
        int limit = Math.Clamp(take, 1, 200);

        IQueryable<Site> query = dbContext.Sites.AsNoTracking();

        if (customerId is { } filter)
        {
            query = query.Where(site => site.CustomerId == filter);
        }

        // The address is a value object; formatting stays in memory so EF only reads columns.
        var rows = await query
            .OrderByDescending(site => site.Name)
            .Take(limit)
            .Select(site => new
            {
                site.Id,
                site.CustomerId,
                site.Name,
                site.Address,
                site.TimeZoneId
            })
            .ToListAsync(cancellationToken);

        List<SiteResponse> sites = rows
            .Select(row => new SiteResponse(
                row.Id,
                row.CustomerId,
                row.Name,
                $"{row.Address.Street}, {row.Address.PostalCode} {row.Address.City}, {row.Address.CountryCode}",
                row.TimeZoneId))
            .ToList();

        return TypedResults.Ok<IReadOnlyCollection<SiteResponse>>(sites);
    }

    /// <summary>Returns a site with its panels.</summary>
    private static async Task<Results<Ok<SiteDetailsResponse>, NotFound>> GetSiteAsync(
        Guid id,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        Site? site = await dbContext.Sites
            .AsNoTracking()
            .Include(s => s.Panels)
            .SingleOrDefaultAsync(s => s.Id == id, cancellationToken);

        if (site is null)
        {
            return TypedResults.NotFound();
        }

        SiteDetailsResponse response = new(
            site.Id,
            site.CustomerId,
            site.Name,
            site.Address.ToString(),
            site.TimeZoneId,
            site.Panels
                .Select(panel => new PanelSummaryResponse(
                    panel.Id,
                    panel.SerialNumber,
                    panel.Model,
                    panel.Status.ToString(),
                    panel.LastSeenAt))
                .ToList(),
            site.QuietHours is null
                ? null
                : new QuietHoursView(
                    site.QuietHours.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                    site.QuietHours.End.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)));

        return TypedResults.Ok(response);
    }

    /// <summary>Payload accepted by <c>POST /api/sites</c>.</summary>
    internal sealed record CreateSiteRequest(
        Guid CustomerId,
        string Name,
        string Street,
        string City,
        string PostalCode,
        string CountryCode,
        string TimeZoneId);

    /// <summary>Compact site representation.</summary>
    internal sealed record SiteResponse(
        Guid Id,
        Guid CustomerId,
        string Name,
        string Address,
        string TimeZoneId);

    /// <summary>Quiet-hours window as returned to clients, or null when the site is always awake.</summary>
    /// <param name="Start">Window start, <c>HH:mm</c>.</param>
    /// <param name="End">Window end, <c>HH:mm</c>.</param>
    internal sealed record QuietHoursView(string Start, string End);

    /// <summary>Site representation with its panels.</summary>
    internal sealed record SiteDetailsResponse(
        Guid Id,
        Guid CustomerId,
        string Name,
        string Address,
        string TimeZoneId,
        IReadOnlyCollection<PanelSummaryResponse> Panels,
        QuietHoursView? QuietHours);

    /// <summary>Panel summary embedded in site responses.</summary>
    internal sealed record PanelSummaryResponse(
        Guid Id,
        string SerialNumber,
        string Model,
        string Status,
        DateTimeOffset? LastSeenAt);
}

/// <summary>Payload accepted by <c>PUT /api/sites/{siteId}/quiet-hours</c>.</summary>
/// <param name="Start">Window start, for example <c>23:00</c>.</param>
/// <param name="End">Window end, for example <c>07:00</c>.</param>
internal sealed record SetQuietHoursRequest(string? Start, string? End);

/// <summary>Quiet-hours window returned by the API.</summary>
/// <param name="Start">Window start.</param>
/// <param name="End">Window end.</param>
internal sealed record QuietHoursResponse(TimeOnly Start, TimeOnly End);
