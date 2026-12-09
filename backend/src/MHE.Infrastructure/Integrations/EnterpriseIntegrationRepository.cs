using Microsoft.EntityFrameworkCore;
using MHE.Application.Common;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Integrations;

public sealed class EnterpriseIntegrationRepository : IEnterpriseIntegrationRepository
{
    private readonly MheDbContext _db;
    private readonly IClock _clock;

    public EnterpriseIntegrationRepository(
        MheDbContext db,
        IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public Task<IntegrationSyncRun?> GetSyncRunByIdempotencyAsync(
        Guid factoryId,
        IntegrationDomain domain,
        string idempotencyKey,
        CancellationToken ct = default) =>
        _db.IntegrationSyncRuns
            .AsNoTracking()
            .FirstOrDefaultAsync(
                r => r.FactoryId == factoryId && r.Domain == domain && r.IdempotencyKey == idempotencyKey,
                ct);

    public Task AddSyncRunAsync(IntegrationSyncRun run, CancellationToken ct = default)
    {
        _db.IntegrationSyncRuns.Add(run);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<IntegrationSyncRun>> ListSyncRunsAsync(
        Guid factoryId,
        IntegrationDomain? domain,
        int take,
        CancellationToken ct = default)
    {
        var query = _db.IntegrationSyncRuns.AsNoTracking().Where(r => r.FactoryId == factoryId);
        if (domain.HasValue)
            query = query.Where(r => r.Domain == domain.Value);

        return await query.OrderByDescending(r => r.StartedAt).Take(take).ToListAsync(ct);
    }

    public Task<IntegrationCheckpoint?> GetCheckpointAsync(
        Guid factoryId,
        IntegrationDomain domain,
        CancellationToken ct = default) =>
        _db.IntegrationCheckpoints.FirstOrDefaultAsync(c => c.FactoryId == factoryId && c.Domain == domain, ct);

    public async Task UpsertCheckpointAsync(
        Guid factoryId,
        IntegrationDomain domain,
        string providerName,
        DateTimeOffset syncTimestampUtc,
        string? cursor,
        CancellationToken ct = default)
    {
        var cp = await _db.IntegrationCheckpoints
            .FirstOrDefaultAsync(c => c.FactoryId == factoryId && c.Domain == domain, ct);

        if (cp is null)
        {
            _db.IntegrationCheckpoints.Add(new IntegrationCheckpoint
            {
                FactoryId = factoryId,
                Domain = domain,
                ProviderName = providerName,
                LastSuccessfulSyncAt = syncTimestampUtc,
                LastCursor = cursor,
                UpdatedAt = _clock.UtcNow
            });
        }
        else
        {
            cp.ProviderName = providerName;
            cp.LastSuccessfulSyncAt = syncTimestampUtc;
            cp.LastCursor = cursor;
            cp.UpdatedAt = _clock.UtcNow;
        }
    }

    public Task AddDeadLetterAsync(IntegrationDeadLetter deadLetter, CancellationToken ct = default)
    {
        _db.IntegrationDeadLetters.Add(deadLetter);
        return Task.CompletedTask;
    }

    public Task<IntegrationDeadLetter?> GetDeadLetterAsync(Guid deadLetterId, CancellationToken ct = default) =>
        _db.IntegrationDeadLetters.FirstOrDefaultAsync(d => d.Id == deadLetterId, ct);

    public async Task<IReadOnlyList<IntegrationDeadLetter>> ListDeadLettersAsync(
        Guid? factoryId,
        DeadLetterStatus? status,
        int take,
        CancellationToken ct = default)
    {
        var query = _db.IntegrationDeadLetters.AsNoTracking().AsQueryable();
        if (factoryId.HasValue)
            query = query.Where(d => d.FactoryId == factoryId.Value);
        if (status.HasValue)
            query = query.Where(d => d.Status == status.Value);

        return await query.OrderByDescending(d => d.CreatedAt).Take(take).ToListAsync(ct);
    }

    public Task<int> CountPendingDeadLettersAsync(
        Guid factoryId,
        IntegrationDomain? domain = null,
        CancellationToken ct = default)
    {
        var query = _db.IntegrationDeadLetters
            .AsNoTracking()
            .Where(d => d.FactoryId == factoryId && d.Status == DeadLetterStatus.PendingRetry);
        if (domain.HasValue)
            query = query.Where(d => d.Domain == domain.Value);
        return query.CountAsync(ct);
    }

    public async Task<IReadOnlyList<ExternalIdentityMapping>> ListIdentityMappingsAsync(
        Guid factoryId,
        int take,
        CancellationToken ct = default) =>
        await _db.ExternalIdentityMappings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.FactoryId == factoryId)
            .OrderByDescending(m => m.UpdatedAt)
            .Take(take)
            .ToListAsync(ct);

    public Task<bool> HasNotificationDeliveryAsync(
        Guid factoryId,
        string idempotencyKey,
        NotificationChannelType channel,
        CancellationToken ct = default) =>
        _db.NotificationDeliveryLogs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(n => n.FactoryId == factoryId && n.IdempotencyKey == idempotencyKey && n.Channel == channel, ct);

    public Task AddNotificationDeliveryLogAsync(NotificationDeliveryLog log, CancellationToken ct = default)
    {
        _db.NotificationDeliveryLogs.Add(log);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<NotificationDeliveryLog>> ListNotificationDeliveryLogsAsync(
        Guid factoryId,
        int take,
        CancellationToken ct = default) =>
        await _db.NotificationDeliveryLogs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => n.FactoryId == factoryId)
            .OrderByDescending(n => n.CreatedAt)
            .Take(take)
            .ToListAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}

public sealed class EnterpriseSyncApplier : IEnterpriseSyncApplier
{
    private readonly MheDbContext _db;
    private readonly IClock _clock;
    private readonly IRealtimeNotifier _notifier;

    public EnterpriseSyncApplier(
        MheDbContext db,
        IClock clock,
        IRealtimeNotifier notifier)
    {
        _db = db;
        _clock = clock;
        _notifier = notifier;
    }

    public async Task<SyncBatchApplyResult> ApplyEmployeesAsync(
        Guid factoryId,
        string providerName,
        IReadOnlyList<ExternalEmployeeRecord> records,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var applied = 0;
        var skipped = 0;
        var failed = 0;
        var notes = new List<string>();

        var existing = await _db.ExternalIdentityMappings
            .IgnoreQueryFilters()
            .Where(m => m.FactoryId == factoryId && m.ProviderName == providerName)
            .ToListAsync(ct);

        var bySubject = existing.ToDictionary(x => x.ExternalSubject, StringComparer.OrdinalIgnoreCase);

        foreach (var rec in records)
        {
            if (string.IsNullOrWhiteSpace(rec.ExternalSubject))
            {
                failed++;
                continue;
            }

            var (ctxType, adminRole) = MapRoleString(rec.RoleCode);
            if (!bySubject.TryGetValue(rec.ExternalSubject, out var entity))
            {
                entity = new ExternalIdentityMapping
                {
                    FactoryId = factoryId,
                    ProviderName = providerName,
                    ExternalSubject = rec.ExternalSubject.Trim(),
                    ExternalEmail = rec.Email?.Trim(),
                    DisplayName = rec.DisplayName.Trim(),
                    ExternalRole = rec.RoleCode,
                    MappedContextType = ctxType,
                    MappedAdminRole = adminRole,
                    DepartmentCode = rec.DepartmentCode,
                    BadgeNumber = rec.BadgeNumber,
                    IsActive = rec.IsActive,
                    CreatedAt = now,
                    UpdatedAt = now
                };
                _db.ExternalIdentityMappings.Add(entity);
                bySubject[entity.ExternalSubject] = entity;
                applied++;
            }
            else
            {
                entity.ExternalEmail = rec.Email?.Trim();
                entity.DisplayName = rec.DisplayName.Trim();
                entity.ExternalRole = rec.RoleCode;
                entity.MappedContextType = ctxType;
                entity.MappedAdminRole = adminRole;
                entity.DepartmentCode = rec.DepartmentCode;
                entity.BadgeNumber = rec.BadgeNumber;
                entity.IsActive = rec.IsActive;
                entity.UpdatedAt = now;
                applied++;

                if (!rec.IsActive)
                {
                    var oidcCode = $"OIDC:{entity.ExternalSubject}";
                    var activeSessions = await _db.ProvisionedContexts
                        .IgnoreQueryFilters()
                        .Where(p => p.FactoryId == factoryId && !p.IsRevoked && p.DeviceOrStationCode == oidcCode)
                        .ToListAsync(ct);
                    foreach (var sess in activeSessions)
                        sess.IsRevoked = true;
                    if (activeSessions.Count > 0)
                        notes.Add($"Revoked {activeSessions.Count} active OIDC session(s) for disabled employee {entity.ExternalSubject}.");
                }
            }
        }

        await _db.SaveChangesAsync(ct);
        return new SyncBatchApplyResult(applied, skipped, failed, notes);
    }

    public async Task<SyncBatchApplyResult> ApplyDriversAsync(
        Guid factoryId,
        IReadOnlyList<ExternalDriverRecord> records,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var applied = 0;
        var skipped = 0;
        var failed = 0;
        var notes = new List<string>();

        var mheTypes = await _db.MheTypes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.FactoryId == factoryId)
            .ToDictionaryAsync(t => t.Code, StringComparer.OrdinalIgnoreCase, ct);

        foreach (var rec in records)
        {
            if (string.IsNullOrWhiteSpace(rec.DriverCode))
            {
                failed++;
                continue;
            }

            var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.DriverCode == rec.DriverCode.Trim(), ct);
            if (driver is null)
            {
                driver = new Driver
                {
                    DriverCode = rec.DriverCode.Trim(),
                    DisplayName = rec.DisplayName.Trim(),
                    BadgeNumber = rec.BadgeNumber.Trim(),
                    IsActive = rec.IsActive,
                    CreatedAt = now
                };
                _db.Drivers.Add(driver);
            }
            else
            {
                var availability = await _db.DriverAvailabilities
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driver.Id, ct);

                if (!rec.IsActive && availability?.CurrentBookingId is not null)
                {
                    skipped++;
                    notes.Add($"Driver {rec.DriverCode} currently has active booking {availability.CurrentBookingId}; preserved active state until completion.");
                    continue;
                }

                driver.DisplayName = rec.DisplayName.Trim();
                driver.BadgeNumber = rec.BadgeNumber.Trim();
                driver.IsActive = rec.IsActive;

                if (!rec.IsActive && availability is not null)
                {
                    availability.IsOnline = false;
                    availability.Status = DriverAvailabilityStatus.Offline;
                    availability.UpdatedAt = now;
                }
            }

            var assignment = await _db.DriverFactoryAssignments
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driver.Id, ct);
            if (assignment is null)
            {
                _db.DriverFactoryAssignments.Add(new DriverFactoryAssignment
                {
                    FactoryId = factoryId,
                    DriverId = driver.Id,
                    IsPrimary = rec.IsPrimaryFactory,
                    IsActive = rec.IsActive,
                    AssignedAt = now
                });
            }
            else
            {
                assignment.IsPrimary = rec.IsPrimaryFactory;
                assignment.IsActive = rec.IsActive;
            }

            foreach (var cert in rec.Certifications)
            {
                if (!mheTypes.TryGetValue(cert.MheTypeCode, out var mheType))
                {
                    notes.Add($"Unknown MHE type '{cert.MheTypeCode}' for driver {rec.DriverCode}; certification skipped.");
                    continue;
                }

                var qual = await _db.DriverQualifications
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(q => q.FactoryId == factoryId && q.DriverId == driver.Id && q.MheTypeId == mheType.Id, ct);
                if (qual is null)
                {
                    _db.DriverQualifications.Add(new DriverQualification
                    {
                        FactoryId = factoryId,
                        DriverId = driver.Id,
                        MheTypeId = mheType.Id,
                        CertificationCode = cert.CertificationCode,
                        ValidFrom = cert.ValidFromUtc,
                        ValidUntil = cert.ValidUntilUtc,
                        IsActive = cert.IsActive
                    });
                }
                else
                {
                    qual.CertificationCode = cert.CertificationCode;
                    qual.ValidFrom = cert.ValidFromUtc;
                    qual.ValidUntil = cert.ValidUntilUtc;
                    qual.IsActive = cert.IsActive;
                }
            }

            applied++;
        }

        await _db.SaveChangesAsync(ct);
        return new SyncBatchApplyResult(applied, skipped, failed, notes);
    }

    public async Task<SyncBatchApplyResult> ApplyMheAssetsAsync(
        Guid factoryId,
        IReadOnlyList<ExternalMheAssetRecord> records,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var applied = 0;
        var skipped = 0;
        var failed = 0;
        var notes = new List<string>();

        var mheTypes = await _db.MheTypes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.FactoryId == factoryId)
            .ToDictionaryAsync(t => t.Code, StringComparer.OrdinalIgnoreCase, ct);

        var locations = await _db.FactoryLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.FactoryId == factoryId)
            .ToDictionaryAsync(l => l.Code, StringComparer.OrdinalIgnoreCase, ct);

        foreach (var rec in records)
        {
            if (string.IsNullOrWhiteSpace(rec.AssetNumber) || !mheTypes.TryGetValue(rec.MheTypeCode, out var mheType))
            {
                failed++;
                notes.Add($"MHE asset {rec.AssetNumber} references unknown MHE type '{rec.MheTypeCode}'.");
                continue;
            }

            locations.TryGetValue(rec.HomeLocationCode ?? string.Empty, out var homeLoc);

            var asset = await _db.MheAssets
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.AssetNumber == rec.AssetNumber.Trim(), ct);

            if (asset is null)
            {
                _db.MheAssets.Add(new MheAsset
                {
                    FactoryId = factoryId,
                    MheTypeId = mheType.Id,
                    AssetNumber = rec.AssetNumber.Trim(),
                    CapacityKg = rec.CapacityKg,
                    HomeLocationId = homeLoc?.Id,
                    LastLatitude = homeLoc?.Latitude,
                    LastLongitude = homeLoc?.Longitude,
                    OperationalStatus = rec.IsRetired ? MheOperationalStatus.Retired : rec.OperationalStatus,
                    AvailabilityStatus = rec.IsRetired || rec.OperationalStatus != MheOperationalStatus.Operational
                        ? MheAvailabilityStatus.Unavailable
                        : MheAvailabilityStatus.Available,
                    UpdatedAt = now
                });
                applied++;
                continue;
            }

            if (asset.CurrentBookingId.HasValue)
            {
                skipped++;
                notes.Add($"Conflict: Asset {asset.AssetNumber} is currently locked by active booking {asset.CurrentBookingId}; inventory mutation deferred.");
                continue;
            }

            // Preserve active maintenance safety lock unless maintenance system clears it.
            var hasOpenSafetyLock = await _db.OperationalAlerts
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(a => a.FactoryId == factoryId
                               && a.MheAssetId == asset.Id
                               && a.AlertType == OperationalAlertType.MaintenanceBlock
                               && a.Status != AlertStatus.Resolved, ct);

            if (hasOpenSafetyLock && rec.OperationalStatus == MheOperationalStatus.Operational)
            {
                skipped++;
                notes.Add($"Conflict: Asset {asset.AssetNumber} has unresolved MAINTENANCE_BLOCK alert; preserved Maintenance safety lock.");
                continue;
            }

            asset.MheTypeId = mheType.Id;
            asset.CapacityKg = rec.CapacityKg;
            if (homeLoc is not null)
                asset.HomeLocationId = homeLoc.Id;

            asset.OperationalStatus = rec.IsRetired ? MheOperationalStatus.Retired : rec.OperationalStatus;
            asset.AvailabilityStatus = asset.OperationalStatus == MheOperationalStatus.Operational
                ? MheAvailabilityStatus.Available
                : MheAvailabilityStatus.Unavailable;
            asset.UpdatedAt = now;
            applied++;
        }

        await _db.SaveChangesAsync(ct);
        return new SyncBatchApplyResult(applied, skipped, failed, notes);
    }

    public async Task<SyncBatchApplyResult> ApplyMaintenanceEventsAsync(
        Guid factoryId,
        IReadOnlyList<ExternalMaintenanceEventRecord> records,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var applied = 0;
        var skipped = 0;
        var failed = 0;
        var notes = new List<string>();
        var pendingAlerts = new List<(OperationalAlert Alert, bool IsNew)>();

        foreach (var ev in records)
        {
            var asset = await _db.MheAssets
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.AssetNumber == ev.AssetNumber.Trim(), ct);

            if (asset is null)
            {
                failed++;
                notes.Add($"Maintenance WO {ev.WorkOrderNumber}: MHE asset '{ev.AssetNumber}' not found.");
                continue;
            }

            var dedupKey = $"MAINT:{asset.Id}:{ev.WorkOrderNumber}";

            if (ev.BlocksDispatch && !ev.IsCleared)
            {
                asset.OperationalStatus = ev.TargetStatus == MheOperationalStatus.Operational
                    ? MheOperationalStatus.Maintenance
                    : ev.TargetStatus;

                if (!asset.CurrentBookingId.HasValue)
                {
                    asset.AvailabilityStatus = MheAvailabilityStatus.Unavailable;
                }
                else
                {
                    notes.Add($"Maintenance block applied to {asset.AssetNumber} (WO {ev.WorkOrderNumber}); asset remains in active booking {asset.CurrentBookingId} until trip completes.");
                }

                asset.UpdatedAt = now;

                var existingAlert = await _db.OperationalAlerts
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DeduplicationKey == dedupKey && a.Status != AlertStatus.Resolved, ct);

                if (existingAlert is null)
                {
                    var alert = new OperationalAlert
                    {
                        FactoryId = factoryId,
                        MheAssetId = asset.Id,
                        BookingId = asset.CurrentBookingId,
                        AlertType = OperationalAlertType.MaintenanceBlock,
                        Severity = ev.Severity,
                        Status = AlertStatus.Open,
                        DeduplicationKey = dedupKey,
                        Title = $"Maintenance Block: {asset.AssetNumber} ({ev.WorkOrderNumber})",
                        Message = ev.Reason,
                        FirstOccurredAt = now,
                        LastOccurredAt = now
                    };
                    _db.OperationalAlerts.Add(alert);
                    pendingAlerts.Add((alert, true));
                }
                else
                {
                    existingAlert.OccurrenceCount++;
                    existingAlert.LastOccurredAt = now;
                    existingAlert.Message = ev.Reason;
                    pendingAlerts.Add((existingAlert, false));
                }

                applied++;
            }
            else if (ev.IsCleared)
            {
                if (asset.CurrentBookingId.HasValue)
                {
                    skipped++;
                    notes.Add($"Maintenance clearance WO {ev.WorkOrderNumber} deferred while asset {asset.AssetNumber} holds booking {asset.CurrentBookingId}.");
                    continue;
                }

                asset.OperationalStatus = MheOperationalStatus.Operational;
                asset.AvailabilityStatus = MheAvailabilityStatus.Available;
                asset.UpdatedAt = now;

                var openAlert = await _db.OperationalAlerts
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DeduplicationKey == dedupKey && a.Status != AlertStatus.Resolved, ct);
                if (openAlert is not null)
                {
                    openAlert.Status = AlertStatus.Resolved;
                    openAlert.ResolvedBy = "MAINTENANCE_SYNC";
                    openAlert.ResolvedAt = now;
                    openAlert.ResolutionNotes = $"Cleared by maintenance WO {ev.WorkOrderNumber}";
                    pendingAlerts.Add((openAlert, false));
                }

                applied++;
            }
        }

        await _db.SaveChangesAsync(ct);

        foreach (var (alert, isNew) in pendingAlerts)
        {
            await _notifier.NotifyOperationalAlertAsync(factoryId, OperationalAlertService.MapDto(alert), isNew, ct);
        }

        return new SyncBatchApplyResult(applied, skipped, failed, notes);
    }

    private static (ContextType ContextType, AdminRole? AdminRole) MapRoleString(string roleCode)
    {
        var normalized = roleCode.Trim().ToUpperInvariant();
        if (normalized.Contains("DRIVER"))
            return (ContextType.DriverPortal, null);
        if (normalized.Contains("SUPER_ADMIN"))
            return (ContextType.FactoryAdmin, AdminRole.SuperAdmin);
        if (normalized.Contains("DISPATCH"))
            return (ContextType.FactoryAdmin, AdminRole.DispatchOperator);
        if (normalized.Contains("FLEET"))
            return (ContextType.FactoryAdmin, AdminRole.FleetManager);
        if (normalized.Contains("AUDITOR"))
            return (ContextType.FactoryAdmin, AdminRole.ReadOnlyAuditor);
        if (normalized.Contains("ADMIN"))
            return (ContextType.FactoryAdmin, AdminRole.FactoryAdmin);

        return (ContextType.UserPortal, null);
    }
}
