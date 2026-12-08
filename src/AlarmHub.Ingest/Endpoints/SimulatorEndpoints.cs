using System.Diagnostics;
using System.Text.Json;
using AlarmHub.Contracts.DeviceEvents;
using AlarmHub.Ingest.Domain;
using AlarmHub.Ingest.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace AlarmHub.Ingest.Endpoints;

/// <summary>
/// Internal endpoint that fabricates a panel event for demos and end-to-end tests.
/// </summary>
/// <remarks>
/// A real panel signs its telemetry with the API key issued at registration. A demo cannot hold that
/// key, so the API proxies to this internal route instead. The route is not part of the public
/// OpenAPI document and, in production, sits behind the cluster network policy.
/// </remarks>
internal static class SimulatorEndpoints
{
    /// <summary>Registers the <c>/internal/simulate-alarm</c> route.</summary>
    /// <param name="app">Application builder.</param>
    public static IEndpointRouteBuilder MapSimulatorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/internal/simulate-alarm", SimulateAsync)
            .ExcludeFromDescription()
            .WithName("SimulateAlarm");

        return app;
    }

    /// <summary>Stores a synthetic alarm event and enqueues it in the outbox.</summary>
    /// <param name="request">Panel to simulate and optional event type.</param>
    /// <param name="dbContext">Ingest database.</param>
    /// <param name="panelDirectory">Panel registry, used to mark the panel as seen.</param>
    /// <param name="timeProvider">Clock.</param>
    /// <param name="loggerFactory">Logger factory.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    private static async Task<Accepted<SimulatedAlarmResponse>> SimulateAsync(
        SimulateAlarmRequest request,
        IngestDbContext dbContext,
        IPanelDirectory panelDirectory,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ILogger logger = loggerFactory.CreateLogger("AlarmHub.Ingest.Simulator");
        DateTimeOffset now = timeProvider.GetUtcNow();
        Guid eventId = Guid.NewGuid();

        DeviceEventType type = request.Type ?? DeviceEventType.AlarmTriggered;
        long sequenceNumber = 1 + now.ToUnixTimeSeconds() % 1000;
        Dictionary<string, string> payload = new() { ["zone"] = request.Zone ?? "1", ["source"] = "console" };

        DeviceEventRecord record = DeviceEventRecord.Create(
            eventId,
            request.PanelId,
            now,
            type.ToString(),
            sequenceNumber,
            JsonSerializer.Serialize(payload),
            now);

        DeviceEventReceivedV1 integrationEvent = new(
            eventId,
            request.PanelId,
            now,
            type,
            sequenceNumber,
            payload,
            now);

        OutboxMessage outbox = OutboxMessage.Create(
            nameof(DeviceEventReceivedV1),
            JsonSerializer.Serialize(integrationEvent),
            Activity.Current?.Id,
            now);

        dbContext.DeviceEvents.Add(record);
        dbContext.OutboxMessages.Add(outbox);
        await dbContext.SaveChangesAsync(cancellationToken);

        // Simulated telemetry proves liveness exactly like a real panel event.
        await panelDirectory.MarkSeenAsync(request.PanelId, cancellationToken);

        IngestLog.EventSimulated(logger, type, request.PanelId, eventId);

        return TypedResults.Accepted($"/device-events/{eventId}", new SimulatedAlarmResponse(eventId, "queued"));
    }

    /// <summary>Request accepted by the simulator.</summary>
    /// <param name="PanelId">Panel that should look like it reported.</param>
    /// <param name="Type">Event type; defaults to <see cref="DeviceEventType.AlarmTriggered"/>.</param>
    /// <param name="Zone">Zone reported in the payload.</param>
    internal sealed record SimulateAlarmRequest(Guid PanelId, DeviceEventType? Type, string? Zone);

    /// <summary>Result returned to the caller.</summary>
    /// <param name="EventId">Generated device event identifier.</param>
    /// <param name="Status">Always "queued".</param>
    internal sealed record SimulatedAlarmResponse(Guid EventId, string Status);
}

