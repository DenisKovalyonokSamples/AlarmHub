using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace AlarmHub.Identity.Endpoints;

/// <summary>
/// Authorization endpoint for the authorization-code flow: the operator signs in, the console or the
/// customer portal receives a code, and the token endpoint exchanges it.
/// </summary>
/// <remarks>
/// The form is rendered here instead of in the SPA on purpose: the password must never leave the
/// identity host, and this way the flow works with nothing but a browser. The GET renders the form
/// with the original query string preserved; the POST validates the credentials and immediately
/// answers the authorization request with a code.
/// </remarks>
internal static class AuthorizationEndpoint
{
    /// <summary>Authentication type used for the issued principal.</summary>
    private const string AuthenticationType = "OpenIddict";

    /// <summary>Maps <c>GET|POST /connect/authorize</c>.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapAuthorizationEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/connect/authorize", ["GET", "POST"], HandleAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();

        return app;
    }

    /// <summary>Shows the sign-in form and answers the authorization request once credentials are valid.</summary>
    /// <param name="context">Current HTTP context.</param>
    /// <param name="configuration">Configuration holding the development password.</param>
    /// <param name="applicationManager">OpenIddict application store, used to read the display name.</param>
    private static async Task<IResult> HandleAsync(
        HttpContext context,
        IConfiguration configuration,
        IOpenIddictApplicationManager applicationManager)
    {
        OpenIddictRequest? request = context.GetOpenIddictServerRequest();

        if (request is null)
        {
            return Results.Problem("Malformed authorization request.", statusCode: StatusCodes.Status400BadRequest);
        }

        string? error = null;
        string? username = null;

        if (HttpMethods.IsPost(context.Request.Method))
        {
            IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted);
            string submitted = form["username"].ToString().Trim();
            string password = form["password"].ToString();
            string? expectedPassword = configuration["Identity:DevPassword"] ?? "dev";

            if (string.IsNullOrWhiteSpace(submitted) || password != expectedPassword)
            {
                error = "Invalid credentials.";
            }
            else
            {
                username = submitted;
            }
        }

        if (username is not null)
        {
            return SignIn(username, request);
        }

        string clientName = request.ClientId ?? "the application";

        if (request.ClientId is not null)
        {
            object? application = await applicationManager.FindByClientIdAsync(request.ClientId);
            string? displayName = application is null ? null : await applicationManager.GetDisplayNameAsync(application);

            if (!string.IsNullOrWhiteSpace(displayName))
            {
                clientName = displayName;
            }
        }

        return Results.Content(RenderForm(request, clientName, error), "text/html", Encoding.UTF8);
    }

    /// <summary>Builds the principal for the signed-in operator and answers with a code.</summary>
    /// <param name="username">Operator e-mail.</param>
    /// <param name="request">Parsed OpenIddict request.</param>
    private static IResult SignIn(string username, OpenIddictRequest request)
    {
        ClaimsIdentity identity = new(AuthenticationType, Claims.Name, Claims.Role);

        identity.AddClaim(new Claim(Claims.Subject, username));
        identity.AddClaim(new Claim(Claims.Name, username));

        // The customer portal resolves its customer from the signed-in e-mail, so the claim must travel
        // in the access token (the API never trusts the request body for identity).
        identity.AddClaim(new Claim(Claims.Email, username));
        identity.SetScopes(request.GetScopes());

        // The console needs an id token as well as an access token, so the name goes to both.
        identity.SetDestinations(static claim => claim.Type switch
        {
            Claims.Name or Claims.Subject or Claims.Email => [Destinations.AccessToken, Destinations.IdentityToken],
            _ => [Destinations.AccessToken]
        });

        return Results.SignIn(
            new ClaimsPrincipal(identity),
            authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>Renders the sign-in form, keeping the original query string so the POST re-answers it.</summary>
    /// <param name="request">Parsed OpenIddict request.</param>
    /// <param name="clientName">Human-readable client name.</param>
    /// <param name="error">Validation message, if any.</param>
    private static string RenderForm(OpenIddictRequest request, string clientName, string? error)
    {
        string action = "/connect/authorize" + QueryString.Create(
        [
            new KeyValuePair<string, string?>("client_id", request.ClientId),
            new KeyValuePair<string, string?>("response_type", request.ResponseType),
            new KeyValuePair<string, string?>("redirect_uri", request.RedirectUri),
            new KeyValuePair<string, string?>("scope", request.Scope),
            new KeyValuePair<string, string?>("state", request.State),
            new KeyValuePair<string, string?>("code_challenge", request.CodeChallenge),
            new KeyValuePair<string, string?>("code_challenge_method", request.CodeChallengeMethod)
        ]);

        string scopes = string.Join(", ", request.GetScopes());

        StringBuilder html = new();
        html.AppendLine("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        html.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        html.AppendLine("<title>AlarmHub sign in</title>");
        html.AppendLine("<style>");
        html.AppendLine(":root{color-scheme:light dark}body{font-family:system-ui,sans-serif;display:grid;place-items:center;min-height:100vh;margin:0;background:#0f172a;color:#e2e8f0}");
        html.AppendLine("form{background:#1e293b;padding:2rem;border-radius:12px;width:min(380px,90vw);box-shadow:0 20px 40px rgba(0,0,0,.4)}");
        html.AppendLine("h1{font-size:1.15rem;margin:0 0 .25rem}p.sub{color:#94a3b8;font-size:.85rem;margin:0 0 1.25rem}");
        html.AppendLine("label{display:block;font-size:.8rem;margin:.75rem 0 .25rem;color:#cbd5e1}");
        html.AppendLine("input{width:100%;padding:.6rem;border-radius:8px;border:1px solid #334155;background:#0f172a;color:#e2e8f0}");
        html.AppendLine("button{width:100%;margin-top:1.25rem;padding:.7rem;border:0;border-radius:8px;background:#2563eb;color:#fff;font-weight:600;cursor:pointer}");
        html.AppendLine(".error{margin-top:.75rem;color:#f87171;font-size:.85rem}.scopes{margin-top:1rem;font-size:.75rem;color:#94a3b8}");
        html.AppendLine("</style></head><body>");
        html.Append("<form method=\"post\" action=\"").Append(HtmlEncoder.Default.Encode(action)).AppendLine("\">");

        // OpenIddict reads a POSTed authorization request from the form body, so the parameters are
        // repeated as hidden fields; the query string on the action alone is not enough.
        foreach ((string name, string? value) in new[]
        {
            ("client_id", request.ClientId),
            ("response_type", request.ResponseType),
            ("redirect_uri", request.RedirectUri),
            ("scope", request.Scope),
            ("state", request.State),
            ("code_challenge", request.CodeChallenge),
            ("code_challenge_method", request.CodeChallengeMethod)
        })
        {
            if (!string.IsNullOrEmpty(value))
            {
                html.Append("<input type=\"hidden\" name=\"").Append(name).Append("\" value=\"")
                    .Append(HtmlEncoder.Default.Encode(value)).AppendLine("\">");
            }
        }

        html.AppendLine("<h1>Sign in to AlarmHub</h1>");
        html.Append("<p class=\"sub\">").Append(HtmlEncoder.Default.Encode(clientName)).AppendLine(" is asking for access.</p>");
        html.AppendLine("<label for=\"username\">E-mail</label><input id=\"username\" name=\"username\" type=\"email\" required autofocus autocomplete=\"username\">");
        html.AppendLine("<label for=\"password\">Password</label><input id=\"password\" name=\"password\" type=\"password\" required autocomplete=\"current-password\">");

        if (!string.IsNullOrWhiteSpace(error))
        {
            html.Append("<p class=\"error\">").Append(HtmlEncoder.Default.Encode(error)).AppendLine("</p>");
        }

        html.Append("<p class=\"scopes\">Scopes: ").Append(HtmlEncoder.Default.Encode(scopes)).AppendLine("</p>");
        html.AppendLine("<button type=\"submit\">Continue</button></form></body></html>");

        return html.ToString();
    }
}
