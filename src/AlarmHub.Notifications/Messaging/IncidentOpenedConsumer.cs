using System.Text.Json;
using AlarmHub.Common.Configuration;
using AlarmHub.Contracts.Incidents;
using AlarmHub.Notifications.Domain;
using AlarmHub.Notifications.Infrastructure;
using AlarmHub.Notifications.Notifications;
using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace AlarmHub.Notifications.Messaging;

/// <summary>
/// Turns <see cref="IncidentOpenedV1"/> into one notification per site contact.
/// </summary>
/// <remarks>
/// Delivery is at-least-once: a record per recipient makes the retry idempotent, so a redelivered
/// message only sends to the people who have not been notified yet. When a site has no contacts the
/// alert goes to the operations inbox, because silence is the worst outcome for an alarm company.
/// </remarks>
/// <param name="processor">Processor bound to the notifications subscription.</param>
/// <param name="scopeFactory">Scope factory for the DbContext.</param>
/// <param name="sender">Delivery provider.</param>
/// <param name="policies">Directory of the site policy: contacts and quiet hours.</param>
/// <param name="configuration">Configuration holding the fallback recipient.</param>
/// <param name="timeProvider">Clock.</param>
/// <param name="logger">Logger.</param>
public sealed partial class IncidentOpenedConsumer(
    ServiceBusProcessor processor,
    IServiceScopeFactory scopeFactory,
    INotificationSender sender,
    ISitePolicyDirectory policies,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<IncidentOpenedConsumer> logger)
    : IHostedService
{
    // StartAsync must return: awaiting the consumer loop here keeps the host from ever starting
    // Kestrel, which would leave the delivery history endpoint unreachable.
    private Task? _consumerLoop;

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        processor.ProcessMessageAsync += HandleMessageAsync;
        processor.ProcessErrorAsync += HandleErrorAsync;

        await processor.StartProcessingAsync(cancellationToken);

        NotificationsLog.ConsumerStarted(logger, processor.EntityPath);

        _consumerLoop = Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await processor.StopProcessingAsync(cancellationToken);
        await processor.DisposeAsync();

        if (_consumerLoop is not null)
        {
            await _consumerLoop;
        }
    }

    /// <summary>Handles one incident message.</summary>
    /// <param name="args">Message context.</param>
    private async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        // Continue the trace started by processing, so one trace covers the whole alert.
        ActivityContext parentContext = default;

        if (args.Message.ApplicationProperties.TryGetValue("traceparent", out object? rawTraceParent)
            && rawTraceParent is string traceParent)
        {
            ActivityContext.TryParse(traceParent, null, out parentContext);
        }

        using Activity? activity = TraceSource.Instance.StartActivity("SendIncidentNotification", ActivityKind.Consumer, parentContext);

        IncidentOpenedV1? incident = JsonSerializer.Deserialize<IncidentOpenedV1>(args.Message.Body);

        if (incident is null)
        {
            NotificationsLog.UnreadableMessage(logger, args.Message.MessageId);
            await args.DeadLetterMessageAsync(args.Message, "invalid-payload", "Body could not be deserialised", args.CancellationToken);
            return;
        }

        using IServiceScope scope = scopeFactory.CreateScope();
        NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();

        IReadOnlyCollection<string> recipients = await ResolveRecipientsAsync(incident, args.CancellationToken);

        if (recipients.Count == 0)
        {
            NotificationsLog.DuplicateIgnored(logger, incident.IncidentId);
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
            return;
        }

        foreach (string recipient in recipients)
        {
            bool alreadyNotified = await dbContext.Notifications
                .AnyAsync(
                    record => record.IncidentId == incident.IncidentId && record.Recipient == recipient,
                    args.CancellationToken);

            if (alreadyNotified)
            {
                NotificationsLog.DuplicateIgnored(logger, incident.IncidentId);
                continue;
            }

            NotificationRecord record = NotificationRecord.Create(
                incident.IncidentId,
                incident.SiteId,
                recipient,
                $"[{incident.Severity}] {incident.Title}");

            dbContext.Notifications.Add(record);

            try
            {
                await sender.SendAsync(record.Recipient, record.Subject, BuildBody(incident), args.CancellationToken);

                record.MarkSent(timeProvider.GetUtcNow());
                await dbContext.SaveChangesAsync(args.CancellationToken);

                NotificationsMetrics.NotificationSent();
                NotificationsLog.IncidentNotified(logger, incident.IncidentId, record.Recipient);
            }
            catch (Exception exception)
            {
                // Keep the record with the error, then abandon so Service Bus retries the message. The
                // recipients that already have a record are skipped on the next attempt.
                record.RegisterFailure(exception.Message);
                await dbContext.SaveChangesAsync(CancellationToken.None);

                NotificationsLog.DeliveryFailed(logger, incident.IncidentId, exception);
                await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
                return;
            }
        }

        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }

    /// <summary>
    /// Resolves who should receive the alert: the site contacts, or the operations inbox when the
    /// customer has not configured anybody yet or the site is inside its quiet hours.
    /// </summary>
    private async Task<IReadOnlyCollection<string>> ResolveRecipientsAsync(
        IncidentOpenedV1 incident,
        CancellationToken cancellationToken)
    {
        SiteNotificationPolicy policy = await policies.GetPolicyAsync(incident.SiteId, cancellationToken);
        string fallback = configuration.GetRequiredValue("Notifications:DefaultRecipient");

        if (policy.Contacts.Count == 0)
        {
            return [fallback];
        }

        // The site's own clock decides whether it is night there, not the server's.
        TimeOnly localTime = TimeOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), ResolveTimeZone(policy.TimeZoneId)).DateTime);

        if (!NotificationPolicy.MayWakeContacts(incident.Severity, localTime, policy.QuietHours))
        {
            // Quiet hours: keep the customer asleep and leave the incident to the operations inbox.
            NotificationsMetrics.QuietHoursDeferred();
            NotificationsLog.QuietHoursDeferred(logger, incident.IncidentId, localTime);
            return [fallback];
        }

        return policy.Contacts;
    }

    /// <summary>Resolves the site's IANA time zone, falling back to UTC when the platform cannot.</summary>
    private static TimeZoneInfo ResolveTimeZone(string timeZoneId)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>Builds the plain-text notification body.</summary>
    /// <param name="incident">Incident that was opened.</param>
    private static string BuildBody(IncidentOpenedV1 incident) =>
        $"""
         Incident: {incident.Title}
         Severity: {incident.Severity}
         Site: {incident.SiteId}
         Panel: {incident.PanelId}
         Opened at (UTC): {incident.OpenedAt:yyyy-MM-dd HH:mm:ss}
         Incident id: {incident.IncidentId}
         """;

    /// <summary>Logs transport-level failures.</summary>
    /// <param name="args">Error context.</param>
    private Task HandleErrorAsync(ProcessErrorEventArgs args)
    {
        NotificationsLog.ServiceBusError(logger, args.Exception, args.EntityPath, args.ErrorSource.ToString());
        return Task.CompletedTask;
    }
}
