using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AlarmHub.IntegrationTests;

/// <summary>Options carrying the portal account used by the test handler.</summary>
public sealed class PortalAuthOptions : AuthenticationSchemeOptions
{
    /// <summary>E-mail the portal account signs in with; the API maps it to a customer.</summary>
    public string Email { get; set; } = string.Empty;
}

/// <summary>
/// Authentication handler for portal tests: a customer account with the portal scopes.
/// </summary>
/// <remarks>
/// Keeping it separate from <see cref="TestAuthHandler"/> is what makes the authorization boundary
/// testable: the console handler deliberately has no portal scopes.
/// </remarks>
public sealed class PortalTestAuthHandler(
    IOptionsMonitor<PortalAuthOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<PortalAuthOptions>(options, logger, encoder)
{
    /// <summary>Scheme name registered by the portal factory.</summary>
    public const string SchemeName = "PortalTest";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string email = Options.Email;

        Claim[] claims =
        [
            new(ClaimTypes.Name, email),
            new(ClaimTypes.Email, email),
            new("scope", "portal.read"),
            new("scope", "portal.write")
        ];

        ClaimsIdentity identity = new(claims, SchemeName);
        ClaimsPrincipal principal = new(identity);

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
