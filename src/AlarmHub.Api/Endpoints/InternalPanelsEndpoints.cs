using AlarmHub.Api.Domain.Panels;
using AlarmHub.Contracts.Panels;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Api.Endpoints;

/// <summary>
/// Internal, service-to-service endpoints. Not exposed through the public gateway.
/// </summary>
/// <remarks>
/// In production these routes sit behind the cluster network policy and an internal service token.
/// They are kept on a separate prefix so the public OpenAPI document can exclude them.
/// </remarks>
internal static class InternalPanelsEndpoints
{
    /// <summary>Registers the <c>/internal/panels</c> route group.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapInternalPanelsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/internal/panels")
            .WithTags("Internal")
            .ExcludeFromDescription();

        group.MapPost("/verify", VerifyPanelKeyAsync)
            .WithName("VerifyPanelKey");

        group.MapGet("/{panelId:guid}", GetPanelAsync)
            .WithName("GetPanelDirectoryEntry");

        // Ingest reports every accepted telemetry event so the registry knows the panel is alive.
        group.MapPost("/{panelId:guid}/heartbeat", RecordHeartbeatAsync)
            .WithName("RecordPanelHeartbeat");

        // Ingest forwards Arm/Disarm telemetry so processing can tell a real alarm from zone activity
        // in a disarmed house.
        group.MapPost("/{panelId:guid}/armed-state", RecordArmedStateAsync)
            .WithName("RecordPanelArmedState");

        // Contacts are read by the notification service when an incident opens, so they travel on the
        // internal prefix instead of the public API.
        RouteGroupBuilder sites = app.MapGroup("/internal/sites")
            .WithTags("Internal")
            .ExcludeFromDescription();

        sites.MapGet("/{siteId:guid}/contacts", ListContactsAsync)
            .WithName("GetSiteContacts");

        sites.MapGet("/{siteId:guid}/notification-policy", GetNotificationPolicyAsync)
            .WithName("GetSiteNotificationPolicy");

        return app;
    }

    /// <summary>
    /// Returns everything the notification service needs to decide who to wake for a site.
    /// </summary>
    /// <remarks>
    /// One call instead of two: the policy is read whenever an incident opens, and splitting it would
    /// double the chance of a partial answer.
    /// </remarks>
    private static async Task<Ok<SiteNotificationPolicyResponse>> GetNotificationPolicyAsync(
        Guid siteId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var site = await dbContext.Sites
            .AsNoTracking()
            .Where(candidate => candidate.Id == siteId)
            .Select(candidate => new
            {
                candidate.TimeZoneId,
                candidate.QuietHours
            })
            .SingleOrDefaultAsync(cancellationToken);

        List<SiteContactEntry> contacts = await dbContext.SiteContacts
            .AsNoTracking()
            .Where(contact => contact.SiteId == siteId)
            .OrderBy(contact => contact.CreatedAt)
            .Select(contact => new SiteContactEntry(contact.Id, contact.Name, contact.Email))
            .ToListAsync(cancellationToken);

        QuietHoursEntry? quietHours = site?.QuietHours is null
            ? null
            : new QuietHoursEntry(site.QuietHours.Start, site.QuietHours.End);

        return TypedResults.Ok(new SiteNotificationPolicyResponse(
            contacts,
            quietHours,
            site?.TimeZoneId ?? "UTC"));
    }

    /// <summary>
    /// Returns the addresses that should receive an alert for a site.
    /// </summary>
    /// <remarks>
    /// An empty list means the site has no contacts yet; the notification service falls back to the
    /// operations inbox in that case.
    /// </remarks>
    private static async Task<Ok<IReadOnlyCollection<SiteContactEntry>>> ListContactsAsync(
        Guid siteId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        List<SiteContactEntry> contacts = await dbContext.SiteContacts
            .AsNoTracking()
            .Where(contact => contact.SiteId == siteId)
            .OrderBy(contact => contact.CreatedAt)
            .Select(contact => new SiteContactEntry(contact.Id, contact.Name, contact.Email))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<SiteContactEntry>>(contacts);
    }

    /// <summary>Policy returned to the notification service.</summary>
    /// <param name="Contacts">Configured addresses.</param>
    /// <param name="QuietHours">Window during which only alarms may wake them, or null.</param>
    /// <param name="TimeZoneId">IANA time zone of the site.</param>
    internal sealed record SiteNotificationPolicyResponse(
        IReadOnlyCollection<SiteContactEntry> Contacts,
        QuietHoursEntry? QuietHours,
        string TimeZoneId);

    /// <summary>Quiet-hours window as returned to service-to-service callers.</summary>
    /// <param name="Start">Window start.</param>
    /// <param name="End">Window end.</param>
    internal sealed record QuietHoursEntry(TimeOnly Start, TimeOnly End);

    /// <summary>Contact row returned to service-to-service callers.</summary>
    /// <param name="Id">Contact identifier.</param>
    /// <param name="Name">Display name.</param>
    /// <param name="Email">Address that receives alerts.</param>
    internal sealed record SiteContactEntry(Guid Id, string Name, string Email);

    /// <summary>
    /// Marks the panel as online after an accepted telemetry event.
    /// </summary>
    /// <remarks>
    /// Heartbeats are folded into the panel row instead of being stored as events: the console only
    /// needs "last seen" and the connectivity state, and the raw telemetry already lives in ingest.
    /// </remarks>
    private static async Task<Results<NoContent, NotFound>> RecordHeartbeatAsync(
        Guid panelId,
        AlarmHubDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        AlarmPanel? panel = await dbContext.Panels
            .SingleOrDefaultAsync(candidate => candidate.Id == panelId, cancellationToken);

        if (panel is null)
        {
            return TypedResults.NotFound();
        }

        panel.MarkSeen(timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.NoContent();
    }

    /// <summary>
    /// Returns the minimal panel projection needed by other services (site and serial number).
    /// </summary>
    private static async Task<Results<Ok<PanelDirectoryResponse>, NotFound>> GetPanelAsync(
        Guid panelId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        PanelDirectoryResponse? panel = await dbContext.Panels
            .AsNoTracking()
            .Where(candidate => candidate.Id == panelId)
            .Select(candidate => new PanelDirectoryResponse(
                candidate.Id,
                candidate.SiteId,
                candidate.SerialNumber,
                candidate.ArmedState))
            .SingleOrDefaultAsync(cancellationToken);

        return panel is null ? TypedResults.NotFound() : TypedResults.Ok(panel);
    }

    /// <summary>Panel projection exposed to other services.</summary>
    /// <param name="Id">Panel identifier.</param>
    /// <param name="SiteId">Owning site.</param>
    /// <param name="SerialNumber">Manufacturer serial number.</param>
    /// <param name="ArmedState">Whether the panel currently watches its zones.</param>
    internal sealed record PanelDirectoryResponse(
        Guid Id,
        Guid SiteId,
        string SerialNumber,
        PanelArmedState ArmedState);

    /// <summary>Stores the arming state reported by the panel.</summary>
    private static async Task<Results<NoContent, NotFound>> RecordArmedStateAsync(
        Guid panelId,
        RecordArmedStateRequest request,
        AlarmHubDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        AlarmPanel? panel = await dbContext.Panels
            .SingleOrDefaultAsync(candidate => candidate.Id == panelId, cancellationToken);

        if (panel is null)
        {
            return TypedResults.NotFound();
        }

        panel.SetArmedState(request.ArmedState, timeProvider.GetUtcNow());
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.NoContent();
    }

    /// <summary>
    /// Checks whether the presented key belongs to the panel. The ingest service calls this on every batch.
    /// </summary>
    private static async Task<Results<Ok<VerifyPanelKeyResponse>, NotFound>> VerifyPanelKeyAsync(
        VerifyPanelKeyRequest request,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        AlarmPanel? panel = await dbContext.Panels
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == request.PanelId, cancellationToken);

        if (panel is null)
        {
            return TypedResults.NotFound();
        }

        bool isValid = PanelApiKeys.Verify(request.ApiKey, panel.ApiKeyHash, panel.ApiKeySalt);

        return TypedResults.Ok(new VerifyPanelKeyResponse(isValid));
    }

    /// <summary>Request body for the verification endpoint.</summary>
    /// <param name="PanelId">Panel identifier.</param>
    /// <param name="ApiKey">Plaintext key presented by the device.</param>
    internal sealed record VerifyPanelKeyRequest(Guid PanelId, string ApiKey);

    /// <summary>Verification result.</summary>
    /// <param name="IsValid">True when the key matches the stored hash.</param>
    internal sealed record VerifyPanelKeyResponse(bool IsValid);

    /// <summary>Arming state reported by a panel.</summary>
    /// <param name="ArmedState">New state.</param>
    internal sealed record RecordArmedStateRequest(PanelArmedState ArmedState);
}
