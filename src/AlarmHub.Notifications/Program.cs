using AlarmHub.Notifications.Endpoints;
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
builder.Services.AddSingleton<INotificationSender, LogNotificationSender>();

// The console reads the delivery history, so this service validates tokens like the others do.
string authority = builder.Configuration["Auth:Authority"] ?? "http://localhost:5082";
string audience = builder.Configuration["Auth:Audience"] ?? "alarmhub-api";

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
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

static bool HasScope(System.Security.Claims.ClaimsPrincipal user, string scope) =>
    user.Claims
        .Where(claim => claim.Type == "scope")
        .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .Contains(scope, StringComparer.Ordinal);

string? serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
string topicName = builder.Configuration["ServiceBus:Topic"] ?? "incidents";
string subscriptionName = builder.Configuration["ServiceBus:Subscription"] ?? "notifications";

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
        }));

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
