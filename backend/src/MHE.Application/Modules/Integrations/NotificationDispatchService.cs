using Microsoft.Extensions.Logging;
using MHE.Application.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Integrations;

public sealed class NotificationDispatchService : IEnterpriseNotificationDispatcher
{
    private readonly IEnumerable<INotificationDeliveryChannel> _channels;
    private readonly IEnterpriseIntegrationRepository _repo;
    private readonly IntegrationResilienceExecutor _executor;
    private readonly EnterpriseIntegrationsOptions _options;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly ILogger<NotificationDispatchService> _logger;

    public NotificationDispatchService(
        IEnumerable<INotificationDeliveryChannel> channels,
        IEnterpriseIntegrationRepository repo,
        IntegrationResilienceExecutor executor,
        EnterpriseIntegrationsOptions options,
        IClock clock,
        IAuditLogger audit,
        ILogger<NotificationDispatchService> logger)
    {
        _channels = channels;
        _repo = repo;
        _executor = executor;
        _options = options;
        _clock = clock;
        _audit = audit;
        _logger = logger;
    }

    public async Task DispatchEventAsync(
        Guid factoryId,
        Guid? bookingId,
        string templateKey,
        string bookingReference,
        IReadOnlyDictionary<string, string> variables,
        string idempotencyKey,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        var notifCfg = _options.Notifications;
        var corr = string.IsNullOrWhiteSpace(correlationId) ? Guid.NewGuid().ToString("N")[..12] : correlationId;
        var (subject, body) = RenderTemplate(templateKey, bookingReference, variables);

        if (notifCfg.Mode == EnterpriseProviderMode.Disabled)
        {
            await TryRecordDisabledLogAsync(factoryId, bookingId, templateKey, notifCfg, subject, body, idempotencyKey, corr, ct);
            return;
        }

        var policy = new ResilientExecutionPolicy(
            IntegrationDomain.Notifications,
            notifCfg.TimeoutSeconds,
            notifCfg.MaxRetries,
            notifCfg.InitialBackoffMs,
            notifCfg.CircuitFailureThreshold,
            notifCfg.CircuitOpenSeconds);

        foreach (var channel in _channels.Where(c => c.IsEnabled))
        {
            try
            {
                if (await _repo.HasNotificationDeliveryAsync(factoryId, idempotencyKey, channel.ChannelType, ct))
                    continue;

                var recipient = ResolveRecipient(channel.ChannelType, notifCfg, variables);
                var req = new NotificationDispatchRequest(
                    factoryId,
                    bookingId,
                    templateKey,
                    bookingReference,
                    recipient,
                    variables,
                    idempotencyKey,
                    corr);

                var res = await _executor.ExecuteAsync(
                    factoryId,
                    policy,
                    $"NOTIFY:{templateKey}:{channel.ChannelType.ToSnakeUpper()}",
                    $"{idempotencyKey}:{channel.ChannelType.ToSnakeUpper()}",
                    corr,
                    new { factoryId, bookingId, channel = channel.ChannelType.ToSnakeUpper(), recipient, subject, body, templateKey },
                    async token =>
                    {
                        await channel.SendAsync(channel.ChannelType, recipient, subject, body, req, token);
                        return true;
                    },
                    queueDeadLetterOnFailure: true,
                    ct: ct);

                var now = _clock.UtcNow;
                await _repo.AddNotificationDeliveryLogAsync(new NotificationDeliveryLog
                {
                    FactoryId = factoryId,
                    BookingId = bookingId,
                    Channel = channel.ChannelType,
                    ProviderName = channel.ProviderName,
                    TemplateKey = templateKey,
                    RecipientAddress = recipient,
                    Subject = subject,
                    BodyPreview = body.Length > 550 ? body[..550] : body,
                    IdempotencyKey = idempotencyKey,
                    Status = res.Succeeded ? "SENT" : "DEAD_LETTERED",
                    AttemptCount = Math.Max(1, res.AttemptsUsed),
                    ErrorMessage = res.ErrorMessage,
                    CorrelationId = corr,
                    CreatedAt = now,
                    DeliveredAt = res.Succeeded ? now : null
                }, ct);

                await _repo.SaveChangesAsync(ct);

                if (!res.Succeeded)
                {
                    await _audit.LogAsync(
                        factoryId,
                        ActorType.SystemWorker,
                        "ENTERPRISE_NOTIFIER",
                        "NOTIFICATION_DELIVERY_FAILED",
                        "NotificationDeliveryLog",
                        idempotencyKey,
                        outcome: "FAILED",
                        metadata: new { channel = channel.ChannelType.ToSnakeUpper(), templateKey, res.ErrorCode, res.ErrorMessage },
                        correlationId: corr,
                        ct: ct);
                }
            }
            catch (Exception ex)
            {
                // Enterprise external notification delivery must NEVER fail booking or operational state transitions.
                _logger.LogError(ex, "Non-blocking error dispatching enterprise notification {Template} via {Channel}.", templateKey, channel.ChannelType);
            }
        }
    }

    public static (string Subject, string Body) RenderTemplate(
        string templateKey,
        string bookingReference,
        IReadOnlyDictionary<string, string> variables)
    {
        variables.TryGetValue("station", out var station);
        variables.TryGetValue("mheType", out var mheType);
        variables.TryGetValue("assetNumber", out var asset);
        variables.TryGetValue("driverCode", out var driver);
        variables.TryGetValue("summary", out var summary);

        return templateKey.ToUpperInvariant() switch
        {
            "BOOKING_CREATED" => (
                $"[CAT MHE] Booking {bookingReference} queued",
                $"Station {station ?? "Plant Floor"} requested {mheType ?? "MHE"}. Reference: {bookingReference}."),
            "DRIVER_ASSIGNED" => (
                $"[CAT MHE] Driver {driver ?? "Assigned"} accepted {bookingReference}",
                $"Operator {driver ?? "Assigned"} with MHE {asset ?? "Allocated"} is en route for {bookingReference}."),
            "PICKUP_VERIFIED" => (
                $"[CAT MHE] Pickup verified for {bookingReference}",
                $"Cargo pickup OTP verified on {bookingReference}. Asset {asset ?? "MHE"} proceeding to drop."),
            "DELIVERY_COMPLETED" => (
                $"[CAT MHE] Delivery completed for {bookingReference}",
                $"Delivery verified and asset released for booking {bookingReference}."),
            "BOOKING_ISSUE_REPORTED" => (
                $"[CAT MHE][ALERT] Issue reported on {bookingReference}",
                summary ?? $"Operational issue escalated for booking {bookingReference}."),
            "MAINTENANCE_BLOCK_APPLIED" => (
                $"[CAT MHE][MAINTENANCE] MHE {asset ?? bookingReference} blocked from dispatch",
                summary ?? $"Maintenance work order blocked asset {asset ?? bookingReference}."),
            _ => (
                $"[CAT MHE] Operational update: {bookingReference}",
                summary ?? $"Event {templateKey} recorded for {bookingReference}.")
        };
    }

    private static string ResolveRecipient(
        NotificationChannelType channel,
        NotificationIntegrationOptions cfg,
        IReadOnlyDictionary<string, string> variables)
    {
        if (variables.TryGetValue("recipient", out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom;

        return channel switch
        {
            NotificationChannelType.Email => cfg.DefaultRecipientEmail,
            NotificationChannelType.Sms => cfg.DefaultSmsRecipient,
            NotificationChannelType.EnterpriseWebhook => string.IsNullOrWhiteSpace(cfg.WebhookUrl) ? "webhook://unconfigured" : cfg.WebhookUrl,
            _ => "SIGNALR_HUB"
        };
    }

    private async Task TryRecordDisabledLogAsync(
        Guid factoryId,
        Guid? bookingId,
        string templateKey,
        NotificationIntegrationOptions cfg,
        string subject,
        string body,
        string idempotencyKey,
        string correlationId,
        CancellationToken ct)
    {
        try
        {
            if (await _repo.HasNotificationDeliveryAsync(factoryId, idempotencyKey, NotificationChannelType.InApp, ct))
                return;

            await _repo.AddNotificationDeliveryLogAsync(new NotificationDeliveryLog
            {
                FactoryId = factoryId,
                BookingId = bookingId,
                Channel = NotificationChannelType.InApp,
                ProviderName = cfg.ProviderName,
                TemplateKey = templateKey,
                RecipientAddress = "IN_APP_HUB",
                Subject = subject,
                BodyPreview = body.Length > 550 ? body[..550] : body,
                IdempotencyKey = idempotencyKey,
                Status = "SKIPPED_DISABLED",
                AttemptCount = 0,
                CorrelationId = correlationId,
                CreatedAt = _clock.UtcNow
            }, ct);
            await _repo.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Skipped recording disabled notification audit row.");
        }
    }
}
