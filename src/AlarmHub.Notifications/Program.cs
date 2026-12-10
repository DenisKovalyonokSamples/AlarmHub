using AlarmHub.Notifications.Infrastructure.Retention;
﻿using AlarmHub.Notifications.Endpoints;
using AlarmHub.Common.Configuration;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.Notifications.Messaging;
using AlarmHub.Notifications.Notifications;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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

builder.Services.AddDbContext<NotificationsDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Notifications")));

builder.Services.AddSingleton(TimeProvider.System);

// The provider is swappable: the log sender is used until a real e-mail provider is configured.
// Contacts live in the API; the notification service reads them at send time and falls back to the
// operations inbox when the directory is unreachable.
builder.Services.AddHttpClient<ISitePolicyDirectory, HttpSitePolicyDirectory>(client =>
    client.BaseAddress = new Uri(builder.Configuration.GetRequiredValue("Services:ApiBaseAddress")));

builder.Services.AddSingleton<INotificationSender, LogNotificationSender>();

// The console reads the delivery history, so this service validates tokens like the others do.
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

builder.Services.AddCors(options => options.AddPolicy("console", policy => policy
    .WithOrigins(builder.Configuration.GetStringArray("Cors:AllowedOrigins"))
    .AllowAnyHeader()
    .AllowAnyMethod()));

static bool HasScope(System.Security.Claims.ClaimsPrincipal user, string scope) =>
    user.Claims
        .Where(claim => claim.Type == "scope")
        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

string? serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
string topicName = builder.Configuration.GetRequiredValue("ServiceBus:Topic");
string subscriptionName = builder.Configuration.GetRequiredValue("ServiceBus:Subscription");

// Validated once at startup so a missing fallback address fails the deployment, not the alert.
_ = builder.Configuration.GetRequiredValue("Notifications:DefaultRecipient");

if (!string.IsNullOrWhiteSpace(serviceBusConnection))
{
    builder.Services.AddSingleton(_ => new ServiceBusClient(serviceBusConnection));

    builder.Services.AddSingleton(provider => provider
        .GetRequiredService<ServiceBusClient>()
        .CreateProcessor(topicName, subscriptionName, new ServiceBusProcessorOptions
        {
            PrefetchCount = 5,
            MaxConcurrentCalls = 2,
            AutoCompleteMessages = false
        }));

    builder.Services.AddHostedService<IncidentOpenedConsumer>();
}

// Sent deliveries expire; failed and pending ones stay until somebody looks at them. The sweep runs
// whether or not a broker is configured, so a local database is cleaned up too.
builder.Services.Configure<NotificationRetentionOptions>(
    builder.Configuration.GetSection(NotificationRetentionOptions.SectionName));
builder.Services.AddScoped<NotificationRetentionSweeper>();
builder.Services.AddHostedService<NotificationRetentionMonitor>();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("alarmhub-notifications"))
    .WithTracing(tracing => tracing
        .AddSource("Azure.Messaging.ServiceBus")
        .AddSource("AlarmHub.Notifications.Trace")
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
    scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().Database.Migrate();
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

app.MapNotificationsEndpoints();

app.Run();

/// <summary>
/// Marker type used by integration tests to boot the notifications service.
/// </summary>
public partial class Program
{
}


