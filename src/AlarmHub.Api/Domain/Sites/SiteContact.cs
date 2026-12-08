namespace AlarmHub.Api.Domain.Sites;

/// <summary>
/// Person the platform notifies when an incident opens at a site.
/// </summary>
/// <remarks>
/// Contacts belong to the site, not the customer: a customer can own a home and an office and want a
/// different person woken up for each. The notification service reads them through an internal API
/// route, so it never keeps a copy of the list.
/// </remarks>
public sealed class SiteContact
{
    /// <summary>Database identifier.</summary>
    public Guid Id { get; private set; }

    /// <summary>Site the contact belongs to.</summary>
    public Guid SiteId { get; private set; }

    /// <summary>Display name used in the notification greeting.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>E-mail address that receives the alert.</summary>
    public string Email { get; private set; } = string.Empty;

    /// <summary>Moment the contact was added, in UTC.</summary>
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Required by EF Core.</summary>
    private SiteContact()
    {
    }

    /// <summary>Adds a contact to a site.</summary>
    /// <param name="siteId">Site identifier.</param>
    /// <param name="name">Display name.</param>
    /// <param name="email">E-mail address.</param>
    /// <param name="now">Current UTC timestamp.</param>
    public static SiteContact Create(Guid siteId, string name, string email, DateTimeOffset now)
    {
        if (siteId == Guid.Empty)
        {
            throw new ArgumentException("Site id is required.", nameof(siteId));
        }

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            throw new ArgumentException("A valid e-mail address is required.", nameof(email));
        }

        return new SiteContact
        {
            Id = Guid.NewGuid(),
            SiteId = siteId,
            Name = string.IsNullOrWhiteSpace(name) ? email : name.Trim(),
            Email = email.Trim(),
            CreatedAt = now
        };
    }
}
