using AlarmHub.Api.Endpoints;
using AlarmHub.Common.Configuration;
using AlarmHub.Api.Infrastructure;
using AlarmHub.Api.Infrastructure.Incidents;
using AlarmHub.Api.Infrastructure.Panels;
using AlarmHub.Api.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

// Problem details give every error a stable RFC 9457 shape, which the future React console relies on.
builder.Services.AddProblemDetails();

// Enums travel as strings: a request with "Motion" is self-describing and does not break when
// a new enum member changes the numeric values.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

// Built-in OpenAPI document is exposed in development at /openapi/v1.json.
builder.Services.AddOpenApi();

// Readiness = the API can reach its database; liveness stays a plain process check.
builder.Services.AddHealthChecks()
    .AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

// One noisy client must not starve the others; the limiter is partitioned per OAuth client.
builder.Services.AddApiRateLimiting(builder.Configuration);

// The allowed browser origins live in configuration: the console and the portal run on different
// ports in development and on different host names in production.
string[] allowedOrigins = builder.Configuration.GetStringArray("Cors:AllowedOrigins");

builder.Services.AddCors(options => options.AddPolicy("console", policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyHeader()
    .AllowAnyMethod()));


// One database per service: the API owns customers, sites, panels and sensors and nothing else.
// The demo simulator proxies to the ingest service, which owns the outbox.
builder.Services.AddHttpClient("ingest", client =>
    client.BaseAddress = new Uri(builder.Configuration.GetRequiredValue("Services:IngestBaseAddress")));

// The customer portal reads incident history through the API, which asks processing for the sites the
// customer owns; the incident service never learns about customers.
builder.Services.AddHttpClient<IIncidentDirectory, HttpIncidentDirectory>(client =>
    client.BaseAddress = new Uri(builder.Configuration.GetRequiredValue("Services:ProcessingBaseAddress")));

builder.Services.AddDbContext<AlarmHubDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("AlarmHub")));

// TimeProvider keeps domain code testable: tests inject a fake clock instead of sleeping.
builder.Services.AddSingleton(TimeProvider.System);

// A panel that stops calling is the failure nobody notices: the sweeper turns silence into an
// Offline status that the console shows and the monitoring centre chases.
builder.Services.Configure<PanelLivenessOptions>(
    builder.Configuration.GetSection(PanelLivenessOptions.SectionName));
builder.Services.AddScoped<PanelOfflineSweeper>();
builder.Services.AddHostedService<PanelOfflineMonitor>();

// Identity: the same code validates tokens from the local OpenIddict server or from Auth0.
// Switching providers is a configuration change, not a code change.
string authority = builder.Configuration.GetRequiredValue("Auth:Authority");
string audience = builder.Configuration.GetRequiredValue("Auth:Audience");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Authority = authority;
        options.Audience = audience;
        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
        options.TokenValidationParameters.ValidateAudience = false;
    });

builder.Services.AddAuthorization(options =>
{
    // The "scope" claim carries a space separated list, so policies split it instead of matching
    // the whole string. Each endpoint asks for the narrowest scope it needs.
    options.AddPolicy("alarms.read", policy => policy.RequireAssertion(context => HasScope(context.User, "alarms.read")));
    options.AddPolicy("alarms.write", policy => policy.RequireAssertion(context => HasScope(context.User, "alarms.write")));

    // The customer portal is a separate audience: a console token cannot read customer data and a
    // portal token cannot touch the operations endpoints.
    options.AddPolicy("portal.read", policy => policy.RequireAssertion(context => HasScope(context.User, "portal.read")));
    options.AddPolicy("portal.write", policy => policy.RequireAssertion(context => HasScope(context.User, "portal.write")));
});

static bool HasScope(System.Security.Claims.ClaimsPrincipal user, string scope) =>
    user.Claims
        .Where(claim => claim.Type == "scope")
        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

// OpenTelemetry is wired once per service; the collector endpoint comes from configuration
// so the same image runs locally (compose) and in Azure (Honeycomb/App Insights exporter).
string? otlpEndpoint = builder.Configuration["OpenTelemetry:Endpoint"];

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("alarmhub-api"))
    .WithTracing(tracing => tracing
        .AddSource("Azure.Messaging.ServiceBus")
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter(options =>
        {
            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                options.Endpoint = new Uri(otlpEndpoint);
            }
        }))
    .WithMetrics(metrics => metrics
        .AddMeter("AlarmHub.*")
        .AddAspNetCoreInstrumentation()
        .AddOtlpExporter(options =>
        {
            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                options.Endpoint = new Uri(otlpEndpoint);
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

// Development convenience: create the schema on startup. Production uses versioned EF migrations
// applied by the deployment pipeline, never EnsureCreated.
if (app.Environment.IsDevelopment())
{
    using IServiceScope scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AlarmHubDbContext>().Database.Migrate();
}

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors("console");

app.UseAuthentication();
app.UseAuthorization();

// Liveness answers "is the process alive"; readiness is the endpoint a load balancer should use.

app.UseRateLimiter();

app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    // Only the checks tagged ready run here, so a slow database probe never marks the process dead.
    Predicate = check => check.Tags.Contains("ready")
});

app.MapCustomersEndpoints();
app.MapSitesEndpoints();
app.MapPanelsEndpoints();
app.MapSiteContactsEndpoints();
app.MapPortalEndpoints();

// Service-to-service routes: reachable only inside the platform network, never through the gateway.
app.MapInternalPanelsEndpoints();

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the API through <c>WebApplicationFactory</c>.
/// </summary>
public partial class Program
{
}


