using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace AlarmHub.Identity.Infrastructure;

/// <summary>
/// Creates the demo OAuth clients and scopes used by local development and integration tests.
/// </summary>
/// <remarks>
/// Seeding is idempotent and self-healing: an existing client is updated to match the descriptor in
/// code, so changing scopes or grant types during development does not require manual SQL.
/// Credentials come from configuration so they never live in source control.
/// </remarks>
internal static class IdentitySeeder
{
    /// <summary>Client id used by the console and by the smoke-test scripts.</summary>
    public const string DemoClientId = "alarmhub-console";

    /// <summary>Public client id used by the React console.</summary>
    public const string SpaClientId = "alarmhub-console-spa";

    /// <summary>Public client id used by the customer portal.</summary>
    public const string PortalClientId = "alarmhub-portal-spa";

    /// <summary>Creates or updates scopes and clients.</summary>
    /// <param name="services">Scoped service provider.</param>
    /// <param name="configuration">Configuration holding the demo client secret.</param>
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration)
    {
        IOpenIddictScopeManager scopeManager = services.GetRequiredService<IOpenIddictScopeManager>();
        IOpenIddictApplicationManager applicationManager = services.GetRequiredService<IOpenIddictApplicationManager>();

        foreach (string scopeName in new[] { "alarms.read", "alarms.write", "devices.ingest", "portal.read", "portal.write" })
        {
            if (await scopeManager.FindByNameAsync(scopeName) is null)
            {
                await scopeManager.CreateAsync(new OpenIddictScopeDescriptor
                {
                    Name = scopeName,
                    DisplayName = scopeName,
                    Resources = { "alarmhub-api" }
                });
            }
        }

        string secret = configuration["Identity:DemoClientSecret"] ?? "dev-secret-change-me";

        await UpsertAsync(applicationManager, new OpenIddictApplicationDescriptor
        {
            ClientId = DemoClientId,
            ClientType = ClientTypes.Confidential,
            ClientSecret = secret,
            DisplayName = "AlarmHub console (demo)",
            Permissions =
            {
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.ClientCredentials,
                Permissions.Prefixes.Scope + "alarms.read",
                Permissions.Prefixes.Scope + "alarms.write",
                Permissions.Prefixes.Scope + "devices.ingest"
            }
        });

        // Public SPA client: no secret, so it uses the authorization-code flow with PKCE (and the
        // development password grant, which the console still offers for a one-click local sign-in;
        // production switches to Auth0 or keeps only the code flow).
        await UpsertAsync(applicationManager, new OpenIddictApplicationDescriptor
        {
            ClientId = SpaClientId,
            ClientType = ClientTypes.Public,
            DisplayName = "AlarmHub operations console (SPA)",
            RedirectUris =
            {
                new Uri("http://localhost:5173/auth/callback"),
                new Uri("http://localhost:3000/auth/callback")
            },
            PostLogoutRedirectUris =
            {
                new Uri("http://localhost:5173/"),
                new Uri("http://localhost:3000/")
            },
            Permissions =
            {
                Permissions.Endpoints.Token,
                Permissions.Endpoints.Authorization,
                Permissions.GrantTypes.Password,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + "alarms.read",
                Permissions.Prefixes.Scope + "alarms.write",
                Permissions.Prefixes.Scope + "offline_access"
            },
            Requirements =
            {
                // PKCE is mandatory for a public client: without it the code could be replayed by
                // anyone who reads the redirect.
                Requirements.Features.ProofKeyForCodeExchange
            }
        });

        // Customer portal: a second public SPA with its own scopes and redirect URI, so a console
        // token cannot read customer data and a portal token cannot touch operations endpoints.
        await UpsertAsync(applicationManager, new OpenIddictApplicationDescriptor
        {
            ClientId = PortalClientId,
            ClientType = ClientTypes.Public,
            DisplayName = "AlarmHub customer portal",
            RedirectUris =
            {
                new Uri("http://localhost:5174/auth/callback")
            },
            PostLogoutRedirectUris =
            {
                new Uri("http://localhost:5174/")
            },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + "portal.read",
                Permissions.Prefixes.Scope + "portal.write",
                Permissions.Prefixes.Scope + "offline_access"
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        });
    }

    /// <summary>Creates the application or replaces its descriptor when it already exists.</summary>
    /// <param name="manager">OpenIddict application manager.</param>
    /// <param name="descriptor">Desired state.</param>
    private static async Task UpsertAsync(
        IOpenIddictApplicationManager manager,
        OpenIddictApplicationDescriptor descriptor)
    {
        object? existing = await manager.FindByClientIdAsync(descriptor.ClientId!);

        if (existing is null)
        {
            await manager.CreateAsync(descriptor);
        }
        else
        {
            try
            {
                await manager.UpdateAsync(existing, descriptor);
            }
            catch (Exception)
            {
                // Descriptor changes that cannot be applied in place (for example a grant-type change)
                // are handled by recreating the client; development only, no tokens need to survive.
                await manager.DeleteAsync(existing);
                await manager.CreateAsync(descriptor);
            }
        }
    }
}
