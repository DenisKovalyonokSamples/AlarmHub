using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace AlarmHub.Identity.Endpoints;

/// <summary>
/// Token endpoint for client credentials, password (development console) and refresh-less flows.
/// </summary>
/// <remarks>
/// OpenIddict validates the incoming request (client id, scopes) and this endpoint authenticates the
/// caller. The password grant exists only so the local React console can sign in without a hosted
/// login page; production replaces it with Auth0 or an authorization-code flow against the portal.
/// </remarks>
internal static class TokenEndpoint
{
    /// <summary>Authentication type used for the issued principal.</summary>
    private const string AuthenticationType = "OpenIddict";

    /// <summary>Maps <c>POST /connect/token</c>.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapTokenEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost("/connect/token", HandleAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    /// <summary>Authenticates the caller and signs the requested token.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="applicationManager">OpenIddict application store.</param>
    /// <param name="configuration">Configuration holding the development password.</param>
    private static async Task<IResult> HandleAsync(
        HttpContext context,
        IOpenIddictApplicationManager applicationManager,
        IConfiguration configuration)
    {
        OpenIddictRequest? request = context.GetOpenIddictServerRequest();

        if (request is null)
        {
            return Results.Problem("Malformed token request.", statusCode: StatusCodes.Status400BadRequest);
        }

        // Authorization-code exchange: OpenIddict validated the code and the PKCE verifier, and the
        // principal it recovered is the one the authorization endpoint signed. Returning it as-is is
        // what makes the issued access token carry the operator's name and scopes.
        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            AuthenticateResult result = await context.AuthenticateAsync(
                OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

            if (!result.Succeeded || result.Principal is null)
            {
                return Results.Problem("Invalid grant.", statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.SignIn(
                result.Principal,
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        // Development console: any operator e-mail with the shared dev password is accepted.
        if (request.IsPasswordGrantType())
        {
            string? expectedPassword = configuration["Identity:DevPassword"] ?? "dev";
            string username = request.Username ?? string.Empty;

            if (string.IsNullOrWhiteSpace(username) || request.Password != expectedPassword)
            {
                return Results.Problem("Invalid credentials.", statusCode: StatusCodes.Status401Unauthorized);
            }

            ClaimsIdentity operatorIdentity = new(AuthenticationType, Claims.Name, Claims.Role);

            operatorIdentity.SetClaim(Claims.Subject, username)
                .SetClaim(Claims.Name, username)
                .SetScopes(request.GetScopes());

            operatorIdentity.SetDestinations(static _ => [Destinations.AccessToken]);

            return Results.SignIn(
                new ClaimsPrincipal(operatorIdentity),
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        // Client credentials: the client authenticates with its secret.
        if (request.ClientId is null || string.IsNullOrEmpty(request.ClientSecret))
        {
            return Results.Problem("Malformed token request.", statusCode: StatusCodes.Status400BadRequest);
        }

        object? application = await applicationManager.FindByClientIdAsync(request.ClientId);

        if (application is null || !await applicationManager.ValidateClientSecretAsync(application, request.ClientSecret))
        {
            return Results.Problem("Invalid client credentials.", statusCode: StatusCodes.Status401Unauthorized);
        }

        ClaimsIdentity identity = new(AuthenticationType, Claims.Name, Claims.Role);

        identity.SetClaim(Claims.Subject, request.ClientId)
            .SetScopes(request.GetScopes());

        // Machine-to-machine: every claim belongs in the access token, none in an id token.
        identity.SetDestinations(static _ => [Destinations.AccessToken]);

        return Results.SignIn(
            new ClaimsPrincipal(identity),
            authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}
