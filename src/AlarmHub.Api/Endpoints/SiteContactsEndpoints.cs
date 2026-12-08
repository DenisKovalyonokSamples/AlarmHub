using AlarmHub.Api.Domain.Sites;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Api.Endpoints;

/// <summary>
/// Site contacts: who gets the alert when an incident opens.
/// </summary>
/// <remarks>
/// The notification service reads the same list through <c>/internal/sites/{id}/contacts</c>, so the
/// customer edits it once and every channel picks it up.
/// </remarks>
internal static class SiteContactsEndpoints
{
    /// <summary>Registers the contact routes for the operations side.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapSiteContactsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/sites/{siteId:guid}/contacts").WithTags("Site contacts");

        group.MapGet("/", ListAsync)
            .WithName("ListSiteContacts")
            .Produces<IReadOnlyCollection<SiteContactResponse>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization("alarms.read");

        group.MapPost("/", AddAsync)
            .WithName("AddSiteContact")
            .Produces<SiteContactResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequireAuthorization("alarms.write");

        group.MapDelete("/{contactId:guid}", RemoveAsync)
            .WithName("RemoveSiteContact")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequireAuthorization("alarms.write");

        return app;
    }

    /// <summary>Lists the contacts of a site.</summary>
    internal static async Task<Results<Ok<IReadOnlyCollection<SiteContactResponse>>, NotFound>> ListAsync(
        Guid siteId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        if (!await dbContext.Sites.AnyAsync(site => site.Id == siteId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        List<SiteContactResponse> contacts = await dbContext.SiteContacts
            .AsNoTracking()
            .Where(contact => contact.SiteId == siteId)
            .OrderBy(contact => contact.Name)
            .Select(contact => new SiteContactResponse(contact.Id, contact.SiteId, contact.Name, contact.Email))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyCollection<SiteContactResponse>>(contacts);
    }

    /// <summary>Adds a contact to a site.</summary>
    private static async Task<Results<Created<SiteContactResponse>, NotFound, Conflict<string>>> AddAsync(
        Guid siteId,
        AddSiteContactRequest request,
        AlarmHubDbContext dbContext,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!await dbContext.Sites.AnyAsync(site => site.Id == siteId, cancellationToken))
        {
            return TypedResults.NotFound();
        }

        string email = (request.Email ?? string.Empty).Trim();

        if (!email.Contains('@', StringComparison.Ordinal))
        {
            return TypedResults.Conflict("A valid e-mail address is required.");
        }

        bool duplicate = await dbContext.SiteContacts
            .AnyAsync(contact => contact.SiteId == siteId && contact.Email == email, cancellationToken);

        if (duplicate)
        {
            return TypedResults.Conflict("That address already receives alerts for this site.");
        }

        SiteContact contact = SiteContact.Create(siteId, request.Name ?? string.Empty, email, timeProvider.GetUtcNow());
        dbContext.SiteContacts.Add(contact);
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.Created(
            $"/api/sites/{siteId}/contacts/{contact.Id}",
            new SiteContactResponse(contact.Id, contact.SiteId, contact.Name, contact.Email));
    }

    /// <summary>Removes a contact from a site.</summary>
    private static async Task<Results<NoContent, NotFound>> RemoveAsync(
        Guid siteId,
        Guid contactId,
        AlarmHubDbContext dbContext,
        CancellationToken cancellationToken)
    {
        SiteContact? contact = await dbContext.SiteContacts
            .SingleOrDefaultAsync(
                candidate => candidate.Id == contactId && candidate.SiteId == siteId,
                cancellationToken);

        if (contact is null)
        {
            return TypedResults.NotFound();
        }

        dbContext.SiteContacts.Remove(contact);
        await dbContext.SaveChangesAsync(cancellationToken);

        return TypedResults.NoContent();
    }

    /// <summary>Contact row returned by the API.</summary>
    internal sealed record SiteContactResponse(Guid Id, Guid SiteId, string Name, string Email);
}

/// <summary>Payload accepted by <c>POST /api/sites/{siteId}/contacts</c>.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Email">Address that receives alerts.</param>
internal sealed record AddSiteContactRequest(string? Name, string? Email);
