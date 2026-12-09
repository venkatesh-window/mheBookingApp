using System.Text.Json;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Admin;

public interface IOperationalAlertService
{
    Task<OperationalAlertDto> RaiseOrIncrementAsync(
        Guid factoryId,
        OperationalAlertType alertType,
        AlertSeverity severity,
        string deduplicationKey,
        string title,
        string message,
        Guid? bookingId = null,
        Guid? driverId = null,
        Guid? mheAssetId = null,
        Guid? edgeId = null,
        object? metadata = null,
        CancellationToken ct = default);
}

public sealed class OperationalAlertService : IOperationalAlertService
{
    private readonly IOperationalAlertRepository _alerts;
    private readonly IRealtimeNotifier _notifier;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly AdminAccessGuard _guard;

    public OperationalAlertService(
        IOperationalAlertRepository alerts,
        IRealtimeNotifier notifier,
        IClock clock,
        IAuditLogger audit,
        AdminAccessGuard guard)
    {
        _alerts = alerts;
        _notifier = notifier;
        _clock = clock;
        _audit = audit;
        _guard = guard;
    }

    public async Task<OperationalAlertDto> RaiseOrIncrementAsync(
        Guid factoryId,
        OperationalAlertType alertType,
        AlertSeverity severity,
        string deduplicationKey,
        string title,
        string message,
        Guid? bookingId = null,
        Guid? driverId = null,
        Guid? mheAssetId = null,
        Guid? edgeId = null,
        object? metadata = null,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var metaJson = metadata is null ? null : JsonSerializer.Serialize(metadata);
        var entity = await _alerts.UpsertAlertAsync(
            factoryId,
            alertType,
            severity,
            deduplicationKey,
            title,
            message,
            bookingId,
            driverId,
            mheAssetId,
            edgeId,
            metaJson,
            now,
            ct);

        MheMetrics.OperationalAlertsRaised.Add(1, new KeyValuePair<string, object?>("alertType", alertType.ToSnakeUpper()));

        var dto = MapDto(entity);
        await _notifier.NotifyOperationalAlertAsync(factoryId, dto, isNew: entity.OccurrenceCount == 1, ct);
        return dto;
    }

    public async Task<IReadOnlyList<OperationalAlertDto>> ListAlertsAsync(
        Guid? factoryId,
        string? status,
        string? severity,
        string? alertType,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "LIST_ALERTS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        AlertStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AlertStatus>(status.Replace("_", string.Empty), ignoreCase: true, out var st))
                throw new AppDomainException("INVALID_ALERT_STATUS", $"Unsupported alert status '{status}'.", 400);
            parsedStatus = st;
        }

        AlertSeverity? parsedSeverity = null;
        if (!string.IsNullOrWhiteSpace(severity))
        {
            if (!Enum.TryParse<AlertSeverity>(severity, ignoreCase: true, out var sv))
                throw new AppDomainException("INVALID_ALERT_SEVERITY", $"Unsupported alert severity '{severity}'.", 400);
            parsedSeverity = sv;
        }

        OperationalAlertType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(alertType))
        {
            if (!Enum.TryParse<OperationalAlertType>(alertType.Replace("_", string.Empty), ignoreCase: true, out var tp))
                throw new AppDomainException("INVALID_ALERT_TYPE", $"Unsupported alert type '{alertType}'.", 400);
            parsedType = tp;
        }

        return await _alerts.ListAlertsAsync(targetFactoryId, parsedStatus, parsedSeverity, parsedType, Math.Max(1, page), Math.Clamp(pageSize, 1, 100), ct);
    }

    public async Task<OperationalAlertDto> AcknowledgeAsync(Guid alertId, Guid? factoryId, AlertOperatorActionRequestDto? request, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "ACKNOWLEDGE_ALERT",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        var alert = await _alerts.GetAlertByIdAsync(targetFactoryId, alertId, ct)
            ?? throw new AppDomainException("ALERT_NOT_FOUND", "Operational alert not found in your authorized factory.", 404);

        if (alert.Status == AlertStatus.Resolved)
            throw new AppDomainException("ALERT_ALREADY_RESOLVED", "Cannot acknowledge an already resolved alert.", 409);

        var now = _clock.UtcNow;
        var actor = _guard.CurrentActorLabel;
        alert.Status = AlertStatus.Acknowledged;
        alert.AcknowledgedBy ??= actor;
        alert.AcknowledgedAt ??= now;
        if (!string.IsNullOrWhiteSpace(request?.Notes))
            alert.ResolutionNotes = request.Notes.Trim();

        await _alerts.SaveChangesAsync(ct);
        await _audit.LogAsync(targetFactoryId, ActorType.FactoryAdmin, actor, "OPERATIONAL_ALERT_ACKNOWLEDGED", "OperationalAlert", alertId.ToString(), ct: ct);

        var dto = MapDto(alert);
        await _notifier.NotifyOperationalAlertAsync(targetFactoryId, dto, isNew: false, ct);
        return dto;
    }

    public async Task<OperationalAlertDto> AssignAsync(Guid alertId, Guid? factoryId, AlertOperatorActionRequestDto request, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "ASSIGN_ALERT",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        var alert = await _alerts.GetAlertByIdAsync(targetFactoryId, alertId, ct)
            ?? throw new AppDomainException("ALERT_NOT_FOUND", "Operational alert not found in your authorized factory.", 404);

        if (alert.Status == AlertStatus.Resolved)
            throw new AppDomainException("ALERT_ALREADY_RESOLVED", "Cannot assign an already resolved alert.", 409);

        var now = _clock.UtcNow;
        var actor = _guard.CurrentActorLabel;
        alert.Status = AlertStatus.InProgress;
        alert.AcknowledgedBy ??= actor;
        alert.AcknowledgedAt ??= now;
        alert.AssignedOperator = string.IsNullOrWhiteSpace(request.AssignedOperator) ? actor : request.AssignedOperator.Trim();
        alert.AssignedAt = now;
        if (!string.IsNullOrWhiteSpace(request.Notes))
            alert.ResolutionNotes = request.Notes.Trim();

        await _alerts.SaveChangesAsync(ct);
        await _audit.LogAsync(targetFactoryId, ActorType.FactoryAdmin, actor, "OPERATIONAL_ALERT_ASSIGNED", "OperationalAlert", alertId.ToString(), metadata: new { alert.AssignedOperator }, ct: ct);

        var dto = MapDto(alert);
        await _notifier.NotifyOperationalAlertAsync(targetFactoryId, dto, isNew: false, ct);
        return dto;
    }

    public async Task<OperationalAlertDto> ResolveAsync(Guid alertId, Guid? factoryId, AlertOperatorActionRequestDto? request, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "RESOLVE_ALERT",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        var alert = await _alerts.GetAlertByIdAsync(targetFactoryId, alertId, ct)
            ?? throw new AppDomainException("ALERT_NOT_FOUND", "Operational alert not found in your authorized factory.", 404);

        if (alert.Status == AlertStatus.Resolved)
            return MapDto(alert);

        var now = _clock.UtcNow;
        var actor = _guard.CurrentActorLabel;
        alert.Status = AlertStatus.Resolved;
        alert.AcknowledgedBy ??= actor;
        alert.AcknowledgedAt ??= now;
        alert.ResolvedBy = actor;
        alert.ResolvedAt = now;
        if (!string.IsNullOrWhiteSpace(request?.Notes))
            alert.ResolutionNotes = request.Notes.Trim();

        await _alerts.SaveChangesAsync(ct);
        await _audit.LogAsync(targetFactoryId, ActorType.FactoryAdmin, actor, "OPERATIONAL_ALERT_RESOLVED", "OperationalAlert", alertId.ToString(), metadata: new { alert.ResolutionNotes }, ct: ct);

        var dto = MapDto(alert);
        await _notifier.NotifyOperationalAlertAsync(targetFactoryId, dto, isNew: false, ct);
        return dto;
    }

    public static OperationalAlertDto MapDto(OperationalAlert a) =>
        new(
            a.Id,
            a.FactoryId,
            a.BookingId,
            a.DriverId,
            a.MheAssetId,
            a.EdgeId,
            a.AlertType.ToSnakeUpper(),
            a.Severity.ToSnakeUpper(),
            a.Status.ToSnakeUpper(),
            a.DeduplicationKey,
            a.Title,
            a.Message,
            a.OccurrenceCount,
            a.AcknowledgedBy,
            a.AcknowledgedAt,
            a.AssignedOperator,
            a.AssignedAt,
            a.ResolutionNotes,
            a.ResolvedBy,
            a.ResolvedAt,
            a.FirstOccurredAt,
            a.LastOccurredAt);
}
