using AlarmHub.Processing.Infrastructure.Retention;
﻿using AlarmHub.Processing.Endpoints;
using AlarmHub.Common.Configuration;
using AlarmHub.Processing.Infrastructure;
using AlarmHub.Processing.Messaging;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// The React console calls this API from the Vite dev server during development.
builder.Services.AddCors(options => options.AddPolicy("console", policy => policy
    .WithOrigins(builder.Configuration.GetStringArray("Cors:AllowedOrigins"))
    .AllowAnyHeader()
    .AllowAnyMethod()));


builder.Services.AddDbContext<ProcessingDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Processing")));

builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddHttpClient<IPanelDirectory, HttpPanelDirectory>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration.GetRequiredValue("Services:ApiBaseAddress"));
});

// The console reads incidents from this service, so it validates tokens the same way the API does.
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
    options.AddPolicy("alarms.read", policy => policy.RequireAssertion(context => HasScope(context.User, "alarms.read")));
    options.AddPolicy("alarms.write", policy => policy.RequireAssertion(context => HasScope(context.User, "alarms.write")));
});

static bool HasScope(System.Security.Claims.ClaimsPrincipal user, string scope) =>
    user.Claims
        .Where(claim => claim.Type == "scope")
        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

string? serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
string consumeTopic = builder.Configuration.GetRequiredValue("ServiceBus:Topic");
string publishTopic = builder.Configuration.GetRequiredValue("ServiceBus:PublishTopic");
string subscriptionName = builder.Configuration.GetRequiredValue("ServiceBus:Subscription");

if (string.IsNullOrWhiteSpace(serviceBusConnection))
{
    // Without a broker the service still starts and serves the read API; no messages will arrive.
    builder.Services.AddSingleton<IIntegrationEventPublisher, LoggingIntegrationEventPublisher>();
}
else
{
    builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));

    builder.Services.AddSingleton(provider => provider
        .GetRequiredService<ServiceBusClient>()
        .CreateSender(publishTopic));

    builder.Services.AddSingleton(provider => provider
        .GetRequiredService<ServiceBusClient>()
        .CreateProcessor(consumeTopic, subscriptionName, new ServiceBusProcessorOptions
        {
            PrefetchCount = 10,
            MaxConcurrentCalls = 4,
            AutoCompleteMessages = false
        }));

    builder.Services.AddSingleton<IIntegrationEventPublisher, ServiceBusIntegrationEventPublisher>();
    builder.Services.AddHostedService<DeviceEventConsumer>();
}

builder.Services.AddHostedService<OutboxDispatcher>();

// Closed incidents expire; open ones never do, however old.
builder.Services.Configure<RetentionOptions>(
    builder.Configuration.GetSection(RetentionOptions.SectionName));
builder.Services.AddScoped<IncidentRetentionSweeper>();
builder.Services.AddHostedService<IncidentRetentionMonitor>();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("alarmhub-processing"))
    .WithTracing(tracing => tracing
        .AddSource("Azure.Messaging.ServiceBus")
        .AddSource("AlarmHub.Processing.Trace")
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddOtlpExporter(options =>
        {
            string? endpoint = builder.Configuration["OpenTelemetry:Endpoint"];

            if (!string.IsNullOrWhiteSpace(endpoint))
            {
                options.Endpoint = new Uri(endpoint);
            }
        }))
    // The same meters leave through OTLP as the traces: the collector prints both locally and the
    // deployment points the exporter at Application Insights.
    .WithMetrics(metrics => metrics
        .AddMeter("AlarmHub.*")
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

// Development convenience: apply migrations at startup (production uses `dotnet ef database update`).
if (app.Environment.IsDevelopment())
{
    using IServiceScope scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<ProcessingDbContext>().Database.Migrate();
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

app.MapIncidentsEndpoints();

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the processing service.
/// </summary>
public partial class Program
{
}


