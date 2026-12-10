using AlarmHub.Ingest.Endpoints;
using AlarmHub.Common.Configuration;
using AlarmHub.Ingest.Infrastructure;
using AlarmHub.Ingest.Messaging;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using OpenTelemetry.Metrics;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

// Panels send event types as readable strings ("AlarmTriggered"), not as numbers.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddDbContext<IngestDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Ingest")));

builder.Services.AddSingleton(TimeProvider.System);

// Panel credentials are validated by the API service, the single owner of the panel registry.
builder.Services.AddHttpClient<IPanelDirectory, HttpPanelDirectory>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration.GetRequiredValue("Services:ApiBaseAddress"));
});

// Service Bus is optional locally: without a connection string the log publisher is used and the
// pipeline stays fully demonstrable. In Azure the same code path talks to a real topic.
string? serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
string topicName = builder.Configuration.GetRequiredValue("ServiceBus:Topic");

if (string.IsNullOrWhiteSpace(serviceBusConnection))
{
    builder.Services.AddSingleton<IIntegrationEventPublisher, LoggingIntegrationEventPublisher>();
}
else
{
    builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));
    builder.Services.AddSingleton(provider => provider
        .GetRequiredService<ServiceBusClient>()
        .CreateSender(topicName));
    builder.Services.AddSingleton<IIntegrationEventPublisher, ServiceBusIntegrationEventPublisher>();
}

builder.Services.AddHostedService<OutboxDispatcher>();

// One panel cannot starve the queue: the limiter is partitioned per panel key and answers 429.
builder.Services.AddPanelRateLimiting(builder.Configuration);

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("alarmhub-ingest"))
    .WithTracing(tracing => tracing
        .AddSource("Azure.Messaging.ServiceBus")
        .AddSource("AlarmHub.Ingest.Trace")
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

// Development convenience: create the schema on startup (production uses EF migrations).
if (app.Environment.IsDevelopment())
{
    using IServiceScope scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<IngestDbContext>().Database.Migrate();
}

// A malformed body (unknown enum value, wrong shape) is the caller's mistake, not a server fault:
// report it as 400 so panels get a clear, retryable answer instead of a 500.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    StatusCodeSelector = exception => exception switch
    {
        BadHttpRequestException badRequest => badRequest.StatusCode,
        JsonException => StatusCodes.Status400BadRequest,
        _ => StatusCodes.Status500InternalServerError
    }
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseRateLimiter();

app.MapHealthChecks("/health/live");
app.MapHealthChecks("/health/ready");
app.MapDeviceEventsEndpoints();
app.MapSimulatorEndpoints();

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the service through <c>WebApplicationFactory</c>.
/// </summary>
public partial class Program
{
}


