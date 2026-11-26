using AlarmHub.Identity.Endpoints;
using AlarmHub.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// Token endpoint protection and future policy-based checks for the identity host itself.
builder.Services.AddAuthorization();

// The React console runs on the Vite dev server during development and calls the token endpoint
// directly, so the origin must be allowed explicitly.
builder.Services.AddCors(options => options.AddPolicy("console", policy => policy
    .WithOrigins("http://localhost:5173")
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

        // Machine-to-machine calls and the development console login.
        options.AllowClientCredentialsFlow();
        options.AllowPasswordFlow();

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

        options.RegisterScopes("alarms.read", "alarms.write", "devices.ingest");

        // Development certificates are fine for containers; production uses a Key Vault certificate.
        options.AddDevelopmentEncryptionCertificate();
        options.AddDevelopmentSigningCertificate();

        var aspNetCore = options.UseAspNetCore()
            .EnableTokenEndpointPassthrough();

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

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the identity service.
/// </summary>
public partial class Program
{
}



