using AlarmHub.Identity.Endpoints;
using AlarmHub.Identity.Infrastructure;
using AlarmHub.Common.Configuration;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// Token endpoint protection and future policy-based checks for the identity host itself.
builder.Services.AddAuthorization();

// The sign-in form is served by this host, so the operator's session lives in a cookie between the
// GET that renders the form and the POST that answers the authorization request. SameSite=Lax keeps
// the cookie on the top-level redirect back from the client.
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "alarmhub.session";
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.SlidingExpiration = true;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.LoginPath = "/connect/authorize";
    });

// The React console runs on the Vite dev server during development and calls the token endpoint
// directly, so the origin must be allowed explicitly.
builder.Services.AddCors(options => options.AddPolicy("console", policy => policy
    .WithOrigins(builder.Configuration.GetStringArray("Cors:AllowedOrigins"))
    .AllowAnyHeader()
    .AllowAnyMethod()));


builder.Services.AddDbContext<IdentityDbContext>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("Identity"));
    options.UseOpenIddict();
});

// Local OIDC server. When Auth:Provider is "Auth0" the api services validate tokens against the
// tenant instead; this service then only serves local development and integration tests.
builder.Services.AddOpenIddict()
    .AddCore(options => options
        .UseEntityFrameworkCore()
        .UseDbContext<IdentityDbContext>())
    .AddServer(options =>
    {
        options.SetTokenEndpointUris("/connect/token");
        options.SetAuthorizationEndpointUris("/connect/authorize");
        // Machine-to-machine calls, the development console login, and the authorization-code flow
        // that the operations console and the customer portal use.
        options.AllowClientCredentialsFlow();
        options.AllowPasswordFlow();
        options.AllowAuthorizationCodeFlow();
        options.AllowRefreshTokenFlow();

        // Signed JWT access tokens instead of encrypted ones: resource services validate them
        // through the discovery document (the same path works for Auth0 in production).
        options.DisableAccessTokenEncryption();

        // In containers the issuer must be the internal service name, otherwise a token requested
        // through localhost carries an issuer the API cannot match against its authority.
        string? issuer = builder.Configuration["Identity:Issuer"];

        if (!string.IsNullOrWhiteSpace(issuer))
        {
            options.SetIssuer(new Uri(issuer));
        }

        options.RegisterScopes("alarms.read", "alarms.write", "devices.ingest", "offline_access");

        // Development certificates are fine for containers; production uses a Key Vault certificate.
        options.AddDevelopmentEncryptionCertificate();
        options.AddDevelopmentSigningCertificate();

        var aspNetCore = options.UseAspNetCore()
            .EnableTokenEndpointPassthrough()
            .EnableAuthorizationEndpointPassthrough()
;

        // The local stack talks plain HTTP inside the docker network; production enforces HTTPS.
        if (builder.Environment.IsDevelopment())
        {
            aspNetCore.DisableTransportSecurityRequirement();
        }
    })
    .AddValidation(options =>
    {
        options.UseLocalServer();
        options.UseAspNetCore();
    });

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("alarmhub-identity"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddOtlpExporter(options =>
        {
            string? endpoint = builder.Configuration["OpenTelemetry:Endpoint"];

            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                options.Endpoint = new Uri(endpoint);
            }
        }));

// Azure Monitor is a second exporter, not a replacement: locally the OTLP collector prints the
// telemetry, in Azure Application Insights stores it. Empty connection string means local run.
string? appInsightsConnectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];

if (!string.IsNullOrWhiteSpace(appInsightsConnectionString))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor(options =>
        options.ConnectionString = appInsightsConnectionString);
}

WebApplication app = builder.Build();

// Development convenience: schema plus a demo client, so `curl` can obtain a token immediately.
if (app.Environment.IsDevelopment())
{
    using IServiceScope scope = app.Services.CreateScope();
    IdentityDbContext dbContext = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
    await dbContext.Database.MigrateAsync();

    await IdentitySeeder.SeedAsync(scope.ServiceProvider, app.Configuration);
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("console");

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");

app.MapTokenEndpoint();
app.MapAuthorizationEndpoint();

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the identity service.
/// </summary>
public partial class Program
{
}





