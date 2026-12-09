using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Routing;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class OperationalAlertRepository : IOperationalAlertRepository
{
    private readonly MheDbContext _db;

    public OperationalAlertRepository(MheDbContext db) => _db = db;

    public async Task<OperationalAlert> UpsertAlertAsync(
        Guid factoryId,
        OperationalAlertType alertType,
        AlertSeverity severity,
        string deduplicationKey,
        string title,
        string message,
        Guid? bookingId,
        Guid? driverId,
        Guid? mheAssetId,
        Guid? edgeId,
        string? metadataJson,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var existing = await _db.OperationalAlerts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a =>
                a.FactoryId == factoryId
                && a.DeduplicationKey == deduplicationKey
                && a.Status != AlertStatus.Resolved, ct);

        if (existing is not null)
        {
            existing.OccurrenceCount += 1;
            existing.LastOccurredAt = utcNow;
            existing.Message = message;
            if (severity > existing.Severity)
                existing.Severity = severity;
            if (metadataJson is not null)
                existing.MetadataJson = metadataJson;
            await _db.SaveChangesAsync(ct);
            return existing;
        }

        var created = new OperationalAlert
        {
            FactoryId = factoryId,
            BookingId = bookingId,
            DriverId = driverId,
            MheAssetId = mheAssetId,
            EdgeId = edgeId,
            AlertType = alertType,
            Severity = severity,
            Status = AlertStatus.Open,
            DeduplicationKey = deduplicationKey,
            Title = title,
            Message = message,
            MetadataJson = metadataJson,
            OccurrenceCount = 1,
            FirstOccurredAt = utcNow,
            LastOccurredAt = utcNow
        };
        _db.OperationalAlerts.Add(created);
        await _db.SaveChangesAsync(ct);
        return created;
    }

    public async Task<IReadOnlyList<OperationalAlertDto>> ListAlertsAsync(
        Guid factoryId,
        AlertStatus? status,
        AlertSeverity? severity,
        OperationalAlertType? alertType,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = _db.OperationalAlerts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.FactoryId == factoryId);

        if (status.HasValue)
            query = query.Where(a => a.Status == status.Value);
        if (severity.HasValue)
            query = query.Where(a => a.Severity == severity.Value);
        if (alertType.HasValue)
            query = query.Where(a => a.AlertType == alertType.Value);

        var rows = await query
            .OrderByDescending(a => a.LastOccurredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return rows.Select(OperationalAlertService.MapDto).ToList();
    }

    public Task<OperationalAlert?> GetAlertByIdAsync(Guid factoryId, Guid alertId, CancellationToken ct = default) =>
        _db.OperationalAlerts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.Id == alertId, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}

public sealed class AdminOperationsRepository : IAdminOperationsRepository
{
    private readonly MheDbContext _db;
    private readonly IPostGisCapabilityProbe _postGis;

    public AdminOperationsRepository(MheDbContext db, IPostGisCapabilityProbe postGis)
    {
        _db = db;
        _postGis = postGis;
    }

    public async Task<AdminDashboardSummaryDto> GetDashboardSummaryAsync(Guid factoryId, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var factory = await _db.Factories.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(f => f.Id == factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Factory not found.", 404);

        var since24h = utcNow.AddHours(-24);

        var activeBookings = await _db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(b => b.FactoryId == factoryId
                && b.Status != BookingStatus.Completed
                && b.Status != BookingStatus.Cancelled
                && b.Status != BookingStatus.Expired
                && b.Status != BookingStatus.Failed, ct);

        var searchingBookings = await _db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(b => b.FactoryId == factoryId && b.Status == BookingStatus.SearchingForDriver, ct);

        var recentBookings = await _db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.FactoryId == factoryId && b.CreatedAt >= since24h)
            .Select(b => b.Status)
            .ToListAsync(ct);

        var assets = await _db.MheAssets.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId)
            .Select(a => new { a.OperationalStatus, a.AvailabilityStatus })
            .ToListAsync(ct);

        var totalMhe = assets.Count;
        var opMhe = assets.Count(a => a.OperationalStatus == MheOperationalStatus.Operational);
        var availMhe = assets.Count(a => a.OperationalStatus == MheOperationalStatus.Operational && a.AvailabilityStatus == MheAvailabilityStatus.Available);
        var inUseMhe = assets.Count(a => a.AvailabilityStatus is MheAvailabilityStatus.Allocated or MheAvailabilityStatus.InUse);
        var utilPct = opMhe > 0 ? Math.Round((inUseMhe * 100.0) / opMhe, 2) : 0.0;

        var driverAvail = await _db.DriverAvailabilities.IgnoreQueryFilters().AsNoTracking()
            .Where(d => d.FactoryId == factoryId)
            .Select(d => new { d.IsOnline, d.Status })
            .ToListAsync(ct);

        var openAlerts = await _db.OperationalAlerts.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId && a.Status != AlertStatus.Resolved)
            .Select(a => new { a.Status, a.Severity })
            .ToListAsync(ct);

        var dev24h = await _db.RouteDeviationEvents.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(d => d.FactoryId == factoryId && d.DetectedAt >= since24h, ct);

        var latencies = await _db.DriverLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.ReceivedAtUtc >= since24h && l.PipelineLatencyMs != null)
            .Select(l => l.PipelineLatencyMs!.Value)
            .ToListAsync(ct);

        double? avgLatency = latencies.Count > 0 ? Math.Round(latencies.Average(), 3) : null;

        return new AdminDashboardSummaryDto(
            factory.Id,
            factory.Code,
            factory.Name,
            utcNow,
            recentBookings.Count,
            activeBookings,
            searchingBookings,
            recentBookings.Count(s => s == BookingStatus.Completed),
            recentBookings.Count(s => s is BookingStatus.Cancelled or BookingStatus.Failed or BookingStatus.Expired or BookingStatus.DriverNotFound),
            totalMhe,
            opMhe,
            availMhe,
            inUseMhe,
            utilPct,
            driverAvail.Count,
            driverAvail.Count(d => d.IsOnline),
            driverAvail.Count(d => d.Status == DriverAvailabilityStatus.OnTrip),
            openAlerts.Count(a => a.Status == AlertStatus.Open),
            openAlerts.Count(a => a.Severity == AlertSeverity.Critical && a.Status != AlertStatus.Resolved),
            openAlerts.Count(a => a.Status is AlertStatus.Acknowledged or AlertStatus.InProgress),
            dev24h,
            avgLatency);
    }

    public async Task<LiveOperationsMapDto> GetLiveOperationsMapAsync(Guid factoryId, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var factory = await _db.Factories.IgnoreQueryFilters()
            .Include(f => f.DispatchConfig)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Factory not found.", 404);

        var staleSec = factory.DispatchConfig?.StaleLocationThresholdSeconds ?? 30.0;

        var locations = await _db.FactoryLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.IsActive)
            .OrderBy(l => l.Code)
            .Select(l => new FactoryLocationDto(l.Id, l.Code, l.Name, l.LocationType.ToSnakeUpper(), l.ZoneName, l.Latitude, l.Longitude, l.LocalX, l.LocalY, l.IsPickupAllowed, l.IsDropAllowed))
            .ToListAsync(ct);

        var nodes = await _db.FactoryRoadNodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.FactoryId == factoryId && n.IsActive)
            .ToListAsync(ct);
        var nodeMap = nodes.ToDictionary(n => n.Id);

        var edges = await _db.FactoryRoadEdges.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .ToListAsync(ct);

        var activeBookingsEntities = await _db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Include(b => b.MheType)
            .Include(b => b.Locations)
            .Include(b => b.Routes)
            .Where(b => b.FactoryId == factoryId
                && b.Status != BookingStatus.Completed
                && b.Status != BookingStatus.Cancelled
                && b.Status != BookingStatus.Expired
                && b.Status != BookingStatus.Failed)
            .OrderByDescending(b => b.CreatedAt)
            .Take(100)
            .ToListAsync(ct);

        var bookingRefMap = activeBookingsEntities.ToDictionary(b => b.Id, b => b.BookingReference);

        var availabilities = await _db.DriverAvailabilities.IgnoreQueryFilters().AsNoTracking()
            .Include(a => a.Driver)
            .Include(a => a.CurrentMheAsset)
                .ThenInclude(m => m!.MheType)
            .Where(a => a.FactoryId == factoryId)
            .ToListAsync(ct);

        var latestLocByDriver = await _db.DriverLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId)
            .GroupBy(l => l.DriverId)
            .Select(g => g.OrderByDescending(x => x.ClientTimestampUtc).First())
            .ToListAsync(ct);
        var latestLocMap = latestLocByDriver.ToDictionary(l => l.DriverId);

        var operators = availabilities.Select(a =>
        {
            latestLocMap.TryGetValue(a.DriverId, out var latest);
            var lat = latest is not null ? (latest.MatchedLatitude ?? latest.FilteredLatitude ?? latest.RawLatitude) : a.CurrentLatitude;
            var lon = latest is not null ? (latest.MatchedLongitude ?? latest.FilteredLongitude ?? latest.RawLongitude) : a.CurrentLongitude;
            var locTs = latest?.ClientTimestampUtc ?? a.LastLocationAt;
            var isStale = locTs is null || (utcNow - locTs.Value).TotalSeconds > staleSec;

            return new LiveOperationsMapMheDto(
                a.DriverId,
                a.Driver.DriverCode,
                a.Driver.DisplayName,
                a.Status.ToSnakeUpper(),
                a.IsOnline,
                a.CurrentMheAssetId,
                a.CurrentMheAsset?.AssetNumber,
                a.CurrentMheAsset?.MheType.Code,
                a.CurrentBookingId,
                a.CurrentBookingId.HasValue && bookingRefMap.TryGetValue(a.CurrentBookingId.Value, out var br) ? br : null,
                lat,
                lon,
                latest?.MapMatchConfidence,
                latest?.ProcessingMode,
                isStale,
                locTs);
        }).ToList();

        var bookingsDto = activeBookingsEntities.Select(b =>
        {
            var p = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
            var d = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);
            var activeRoute = b.Routes.Where(r => r.IsActive).OrderByDescending(r => r.CalculatedAt).ThenByDescending(r => r.RouteVersion).FirstOrDefault();

            return new LiveOperationsBookingDto(
                b.Id,
                b.BookingReference,
                b.Status.ToSnakeUpper(),
                b.MheType.Code,
                p is null ? new BookingLocationDto("PICKUP", null, string.Empty, 0, 0) : new BookingLocationDto("PICKUP", p.FactoryLocationId, p.Label, p.Latitude, p.Longitude),
                d is null ? new BookingLocationDto("DROP", null, string.Empty, 0, 0) : new BookingLocationDto("DROP", d.FactoryLocationId, d.Label, d.Latitude, d.Longitude),
                activeRoute is null ? null : BookingRoutingService.ToSummaryDto(activeRoute));
        }).ToList();

        var openAlerts = await _db.OperationalAlerts.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId && a.Status != AlertStatus.Resolved)
            .OrderByDescending(a => a.Severity)
            .ThenByDescending(a => a.LastOccurredAt)
            .Take(50)
            .ToListAsync(ct);

        return new LiveOperationsMapDto(
            factory.Id,
            factory.Code,
            factory.Name,
            factory.CenterLatitude,
            factory.CenterLongitude,
            factory.GeofenceRadiusMeters,
            factory.GeofencePolygonGeoJson,
            locations,
            nodes.Select(n => new LiveOperationsRoadNodeDto(n.Id, n.NodeCode, n.Name, n.NodeType.ToSnakeUpper(), n.Latitude, n.Longitude, n.IsRestrictedZone)).ToList(),
            edges.Where(e => nodeMap.ContainsKey(e.StartNodeId) && nodeMap.ContainsKey(e.EndNodeId))
                .Select(e =>
                {
                    var sn = nodeMap[e.StartNodeId];
                    var en = nodeMap[e.EndNodeId];
                    return new LiveOperationsRoadEdgeDto(e.Id, e.EdgeCode, e.StartNodeId, e.EndNodeId, sn.Latitude, sn.Longitude, en.Latitude, en.Longitude, e.DistanceMeters, e.SpeedLimitMps, e.IsOneWay, e.RoadStatus.ToSnakeUpper(), e.IsRestrictedZone);
                }).ToList(),
            operators,
            bookingsDto,
            openAlerts.Select(OperationalAlertService.MapDto).ToList());
    }

    public async Task<AnalyticsReportDto> GetAnalyticsReportAsync(
        Guid factoryId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var windowSeconds = Math.Max(1.0, (toUtc - fromUtc).TotalSeconds);

        var bookings = await _db.Bookings.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.FactoryId == factoryId && b.CreatedAt >= fromUtc && b.CreatedAt <= toUtc)
            .ToListAsync(ct);

        var completed = bookings.Where(b => b.Status == BookingStatus.Completed).ToList();
        var completionRate = bookings.Count > 0 ? Math.Round((completed.Count * 100.0) / bookings.Count, 2) : 0.0;

        var dispatchDurations = bookings
            .Where(b => b.DispatchStartedAt.HasValue && b.AcceptedAt.HasValue)
            .Select(b => Math.Max(0.0, (b.AcceptedAt!.Value - b.DispatchStartedAt!.Value).TotalSeconds))
            .ToList();
        var avgDispatchSec = dispatchDurations.Count > 0 ? Math.Round(dispatchDurations.Average(), 2) : 0.0;

        var tripDurations = completed
            .Where(b => b.AcceptedAt.HasValue && b.CompletedAt.HasValue)
            .Select(b => Math.Max(0.0, (b.CompletedAt!.Value - b.AcceptedAt!.Value).TotalSeconds))
            .ToList();
        var avgTripSec = tripDurations.Count > 0 ? Math.Round(tripDurations.Average(), 2) : 0.0;

        var assets = await _db.MheAssets.IgnoreQueryFilters().AsNoTracking()
            .Include(a => a.MheType)
            .Where(a => a.FactoryId == factoryId)
            .ToListAsync(ct);

        // Bookings / assignments overlapping [fromUtc, toUtc] cleanly for exact interval MHE Utilization computation
        var assignments = await _db.BookingAssignments.IgnoreQueryFilters().AsNoTracking()
            .Include(a => a.Driver)
            .Where(a => a.FactoryId == factoryId
                && a.AssignedAt <= toUtc
                && (a.ReleasedAt == null || a.ReleasedAt >= fromUtc))
            .ToListAsync(ct);

        var assetRows = assets.Select(a =>
        {
            var assignedSec = assignments
                .Where(asn => asn.MheAssetId == a.Id)
                .Sum(asn =>
                {
                    var s = asn.AssignedAt > fromUtc ? asn.AssignedAt : fromUtc;
                    var eEnd = asn.ReleasedAt ?? (utcNow < toUtc ? utcNow : toUtc);
                    if (eEnd > toUtc) eEnd = toUtc;
                    return eEnd > s ? (eEnd - s).TotalSeconds : 0.0;
                });

            var pct = Math.Clamp(Math.Round((assignedSec / windowSeconds) * 100.0, 2), 0.0, 100.0);
            return new AnalyticsAssetUtilizationDto(a.Id, a.AssetNumber, a.MheType.Code, Math.Round(assignedSec, 2), windowSeconds, pct);
        }).OrderByDescending(x => x.UtilizationPercent).ToList();

        var operationalAssets = assets.Where(a => a.OperationalStatus == MheOperationalStatus.Operational).ToList();
        var totalAvailableAssetSeconds = operationalAssets.Count * windowSeconds;
        var totalAssignedOpSeconds = assetRows
            .Where(r => operationalAssets.Any(op => op.Id == r.AssetId))
            .Sum(r => r.AssignedOperatingSeconds);
        var overallUtilPct = totalAvailableAssetSeconds > 0
            ? Math.Clamp(Math.Round((totalAssignedOpSeconds / totalAvailableAssetSeconds) * 100.0, 2), 0.0, 100.0)
            : 0.0;

        var deviations = await _db.RouteDeviationEvents.IgnoreQueryFilters().AsNoTracking()
            .Where(d => d.FactoryId == factoryId && d.DetectedAt >= fromUtc && d.DetectedAt <= toUtc)
            .Select(d => d.DriverId)
            .ToListAsync(ct);

        var otpLockouts = await _db.AuditLogs.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(a => a.FactoryId == factoryId && a.Action == "PICKUP_OTP_VERIFY_FAILED" && a.Outcome == "LOCKED" && a.OccurredAt >= fromUtc && a.OccurredAt <= toUtc, ct);

        var delayReports = await _db.DelayReports.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(d => d.FactoryId == factoryId && d.CreatedAt >= fromUtc && d.CreatedAt <= toUtc, ct);

        var latencies = await _db.DriverLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.ReceivedAtUtc >= fromUtc && l.ReceivedAtUtc <= toUtc && l.PipelineLatencyMs != null)
            .Select(l => l.PipelineLatencyMs!.Value)
            .ToListAsync(ct);

        var drivers = await _db.DriverFactoryAssignments.IgnoreQueryFilters().AsNoTracking()
            .Include(da => da.Driver)
            .Where(da => da.FactoryId == factoryId && da.IsActive)
            .Select(da => da.Driver)
            .ToListAsync(ct);

        var drvRows = drivers.Select(d =>
        {
            var drvCompleted = completed.Count(b => b.AssignedDriverId == d.Id);
            var drvSec = assignments
                .Where(asn => asn.DriverId == d.Id)
                .Sum(asn =>
                {
                    var s = asn.AssignedAt > fromUtc ? asn.AssignedAt : fromUtc;
                    var eEnd = asn.ReleasedAt ?? (utcNow < toUtc ? utcNow : toUtc);
                    if (eEnd > toUtc) eEnd = toUtc;
                    return eEnd > s ? (eEnd - s).TotalSeconds : 0.0;
                });
            var drvDev = deviations.Count(x => x == d.Id);
            return new AnalyticsDriverPerformanceDto(d.Id, d.DriverCode, d.DisplayName, drvCompleted, Math.Round(drvSec, 2), drvDev);
        }).OrderByDescending(x => x.CompletedTrips).ToList();

        return new AnalyticsReportDto(
            factoryId,
            fromUtc,
            toUtc,
            "MHE Utilization (%) = (Sum of Assigned Operating Seconds in Window) / (Operational MHE Units * Window Seconds) * 100",
            bookings.Count,
            completed.Count,
            bookings.Count(b => b.Status == BookingStatus.Cancelled),
            bookings.Count(b => b.Status == BookingStatus.DriverNotFound),
            completionRate,
            avgDispatchSec,
            avgTripSec,
            overallUtilPct,
            deviations.Count,
            otpLockouts,
            delayReports,
            latencies.Count > 0 ? Math.Round(latencies.Average(), 3) : null,
            assetRows,
            drvRows);
    }

    public async Task<IReadOnlyList<AuditLogEntryDto>> GetAuditLogsAsync(
        Guid factoryId,
        string? action,
        string? actorType,
        string? entityType,
        string? outcome,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var q = _db.AuditLogs.IgnoreQueryFilters().AsNoTracking().Where(a => a.FactoryId == factoryId);

        if (!string.IsNullOrWhiteSpace(action))
            q = q.Where(a => a.Action == action.Trim());
        if (!string.IsNullOrWhiteSpace(entityType))
            q = q.Where(a => a.EntityType == entityType.Trim());
        if (!string.IsNullOrWhiteSpace(outcome))
            q = q.Where(a => a.Outcome == outcome.Trim());
        if (!string.IsNullOrWhiteSpace(actorType) && Enum.TryParse<ActorType>(actorType.Replace("_", string.Empty), ignoreCase: true, out var at))
            q = q.Where(a => a.ActorType == at);
        if (fromUtc.HasValue)
            q = q.Where(a => a.OccurredAt >= fromUtc.Value.ToUniversalTime());
        if (toUtc.HasValue)
            q = q.Where(a => a.OccurredAt <= toUtc.Value.ToUniversalTime());

        var rows = await q.OrderByDescending(a => a.OccurredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return rows.Select(a => new AuditLogEntryDto(
            a.Id, a.FactoryId, a.ActorType.ToSnakeUpper(), a.ActorId, a.Action, a.EntityType, a.EntityId, a.Outcome, a.MetadataJson, a.CorrelationId, a.OccurredAt)).ToList();
    }

    public async Task<SystemHealthMetricsDto> GetSystemHealthMetricsAsync(
        DateTimeOffset utcNow,
        double uptimeSeconds,
        bool redisEnabled,
        string envName,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var canConnect = await _db.Database.CanConnectAsync(ct);
        sw.Stop();

        var pgGis = await _postGis.IsPostGisAvailableAsync(_db, ct);
        var factoriesCount = await _db.Factories.IgnoreQueryFilters().CountAsync(f => f.IsActive, ct);
        var activeSessions = await _db.TrackingSessions.IgnoreQueryFilters().CountAsync(s => s.SessionStatus == TrackingSessionStatus.Active, ct);
        var openAlerts = await _db.OperationalAlerts.IgnoreQueryFilters().CountAsync(a => a.Status != AlertStatus.Resolved, ct);

        return new SystemHealthMetricsDto(
            canConnect ? "HEALTHY" : "DEGRADED",
            utcNow,
            Math.Round(uptimeSeconds, 1),
            canConnect,
            Math.Round(sw.Elapsed.TotalMilliseconds, 2),
            pgGis,
            redisEnabled,
            factoriesCount,
            activeSessions,
            openAlerts,
            envName);
    }

    public async Task<IReadOnlyList<AdminFactoryDto>> ListFactoriesAsync(Guid? scopedFactoryId, CancellationToken ct = default)
    {
        var q = _db.Factories.IgnoreQueryFilters().Include(f => f.DispatchConfig).AsNoTracking();
        if (scopedFactoryId.HasValue)
            q = q.Where(f => f.Id == scopedFactoryId.Value);

        var rows = await q.OrderBy(f => f.Code).ToListAsync(ct);
        return rows.Select(MapFactory).ToList();
    }

    public async Task<AdminFactoryDto> CreateFactoryAsync(CreateFactoryRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await _db.Factories.IgnoreQueryFilters().AnyAsync(f => f.Code == code, ct))
            throw new AppDomainException("DUPLICATE_FACTORY_CODE", $"Factory code '{code}' already exists.", 409);

        var fac = new Factory
        {
            Code = code,
            Name = req.Name.Trim(),
            Timezone = string.IsNullOrWhiteSpace(req.Timezone) ? "UTC" : req.Timezone.Trim(),
            CenterLatitude = req.CenterLatitude,
            CenterLongitude = req.CenterLongitude,
            GeofenceRadiusMeters = req.GeofenceRadiusMeters,
            GeofencePolygonGeoJson = req.GeofencePolygonGeoJson,
            IsActive = true,
            IsPilot = req.IsPilot,
            CreatedAt = utcNow,
            DispatchConfig = new FactoryDispatchConfig { UpdatedAt = utcNow }
        };

        _db.Factories.Add(fac);
        await _db.SaveChangesAsync(ct);
        return MapFactory(fac);
    }

    public async Task<AdminFactoryDto> UpdateFactoryAsync(Guid factoryId, UpdateFactoryRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var fac = await _db.Factories.IgnoreQueryFilters().Include(f => f.DispatchConfig).FirstOrDefaultAsync(f => f.Id == factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Factory not found.", 404);

        fac.Name = req.Name.Trim();
        fac.Timezone = req.Timezone.Trim();
        fac.CenterLatitude = req.CenterLatitude;
        fac.CenterLongitude = req.CenterLongitude;
        fac.GeofenceRadiusMeters = req.GeofenceRadiusMeters;
        fac.IsActive = req.IsActive;
        fac.IsPilot = req.IsPilot;
        fac.GeofencePolygonGeoJson = req.GeofencePolygonGeoJson;
        await _db.SaveChangesAsync(ct);
        return MapFactory(fac);
    }

    public async Task<IReadOnlyList<AdminMheTypeDto>> ListMheTypesAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.MheTypes.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.FactoryId == factoryId)
            .OrderBy(m => m.Code)
            .Select(m => new AdminMheTypeDto(m.Id, m.FactoryId, m.Code, m.Name, m.Description, m.MinCapacityKg, m.MaxCapacityKg, m.DefaultSpeedMps, m.IconKey, m.IsActive))
            .ToListAsync(ct);

    public async Task<AdminMheTypeDto> CreateMheTypeAsync(Guid factoryId, UpsertMheTypeRequestDto req, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await _db.MheTypes.IgnoreQueryFilters().AnyAsync(m => m.FactoryId == factoryId && m.Code == code, ct))
            throw new AppDomainException("DUPLICATE_MHE_TYPE", $"MHE type '{code}' already exists in this factory.", 409);

        var entity = new MheType
        {
            FactoryId = factoryId,
            Code = code,
            Name = req.Name.Trim(),
            Description = req.Description.Trim(),
            MinCapacityKg = req.MinCapacityKg,
            MaxCapacityKg = req.MaxCapacityKg,
            DefaultSpeedMps = req.DefaultSpeedMps,
            IconKey = string.IsNullOrWhiteSpace(req.IconKey) ? "forklift" : req.IconKey.Trim(),
            IsActive = req.IsActive
        };
        _db.MheTypes.Add(entity);
        await _db.SaveChangesAsync(ct);
        return new(entity.Id, entity.FactoryId, entity.Code, entity.Name, entity.Description, entity.MinCapacityKg, entity.MaxCapacityKg, entity.DefaultSpeedMps, entity.IconKey, entity.IsActive);
    }

    public async Task<AdminMheTypeDto> UpdateMheTypeAsync(Guid factoryId, Guid mheTypeId, UpsertMheTypeRequestDto req, CancellationToken ct = default)
    {
        var entity = await _db.MheTypes.IgnoreQueryFilters().FirstOrDefaultAsync(m => m.FactoryId == factoryId && m.Id == mheTypeId, ct)
            ?? throw new AppDomainException("MHE_TYPE_NOT_FOUND", "MHE type not found.", 404);

        entity.Name = req.Name.Trim();
        entity.Description = req.Description.Trim();
        entity.MinCapacityKg = req.MinCapacityKg;
        entity.MaxCapacityKg = req.MaxCapacityKg;
        entity.DefaultSpeedMps = req.DefaultSpeedMps;
        entity.IconKey = string.IsNullOrWhiteSpace(req.IconKey) ? "forklift" : req.IconKey.Trim();
        entity.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);
        return new(entity.Id, entity.FactoryId, entity.Code, entity.Name, entity.Description, entity.MinCapacityKg, entity.MaxCapacityKg, entity.DefaultSpeedMps, entity.IconKey, entity.IsActive);
    }

    public async Task<IReadOnlyList<AdminMheAssetDto>> ListMheAssetsAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.MheAssets.IgnoreQueryFilters().AsNoTracking()
            .Include(a => a.MheType)
            .Where(a => a.FactoryId == factoryId)
            .OrderBy(a => a.AssetNumber)
            .Select(a => new AdminMheAssetDto(a.Id, a.FactoryId, a.MheTypeId, a.MheType.Code, a.AssetNumber, a.CapacityKg, a.OperationalStatus.ToSnakeUpper(), a.AvailabilityStatus.ToSnakeUpper(), a.CurrentBookingId))
            .ToListAsync(ct);

    public async Task<AdminMheAssetDto> CreateMheAssetAsync(Guid factoryId, UpsertMheAssetRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var mheType = await _db.MheTypes.IgnoreQueryFilters().FirstOrDefaultAsync(m => m.FactoryId == factoryId && m.Id == req.MheTypeId, ct)
            ?? throw new AppDomainException("MHE_TYPE_NOT_FOUND", "MHE type does not belong to target factory.", 404);

        var num = req.AssetNumber.Trim().ToUpperInvariant();
        if (await _db.MheAssets.IgnoreQueryFilters().AnyAsync(a => a.FactoryId == factoryId && a.AssetNumber == num, ct))
            throw new AppDomainException("DUPLICATE_MHE_ASSET", $"Asset '{num}' already exists in this factory.", 409);

        var asset = new MheAsset
        {
            FactoryId = factoryId,
            MheTypeId = mheType.Id,
            AssetNumber = num,
            CapacityKg = req.CapacityKg,
            OperationalStatus = MheOperationalStatus.Operational,
            AvailabilityStatus = MheAvailabilityStatus.Available,
            UpdatedAt = utcNow
        };
        _db.MheAssets.Add(asset);
        await _db.SaveChangesAsync(ct);
        return new(asset.Id, asset.FactoryId, asset.MheTypeId, mheType.Code, asset.AssetNumber, asset.CapacityKg, asset.OperationalStatus.ToSnakeUpper(), asset.AvailabilityStatus.ToSnakeUpper(), asset.CurrentBookingId);
    }

    public async Task<AdminMheAssetDto> UpdateMheAssetAsync(Guid factoryId, Guid assetId, UpsertMheAssetRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var asset = await _db.MheAssets.IgnoreQueryFilters().Include(a => a.MheType).FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.Id == assetId, ct)
            ?? throw new AppDomainException("MHE_ASSET_NOT_FOUND", "MHE asset not found.", 404);

        asset.CapacityKg = req.CapacityKg;
        asset.UpdatedAt = utcNow;
        await _db.SaveChangesAsync(ct);
        return new(asset.Id, asset.FactoryId, asset.MheTypeId, asset.MheType.Code, asset.AssetNumber, asset.CapacityKg, asset.OperationalStatus.ToSnakeUpper(), asset.AvailabilityStatus.ToSnakeUpper(), asset.CurrentBookingId);
    }

    public async Task<AdminMheAssetDto> UpdateMheAssetStatusAsync(Guid factoryId, Guid assetId, MheOperationalStatus status, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var asset = await _db.MheAssets.IgnoreQueryFilters().Include(a => a.MheType).FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.Id == assetId, ct)
            ?? throw new AppDomainException("MHE_ASSET_NOT_FOUND", "MHE asset not found.", 404);

        if (status != MheOperationalStatus.Operational && asset.CurrentBookingId.HasValue)
            throw new AppDomainException("MHE_IN_ACTIVE_BOOKING", "Cannot mark MHE asset out of service while allocated to an active booking.", 409);

        asset.OperationalStatus = status;
        asset.AvailabilityStatus = status == MheOperationalStatus.Operational ? MheAvailabilityStatus.Available : MheAvailabilityStatus.Unavailable;
        asset.UpdatedAt = utcNow;
        await _db.SaveChangesAsync(ct);
        return new(asset.Id, asset.FactoryId, asset.MheTypeId, asset.MheType.Code, asset.AssetNumber, asset.CapacityKg, asset.OperationalStatus.ToSnakeUpper(), asset.AvailabilityStatus.ToSnakeUpper(), asset.CurrentBookingId);
    }

    public async Task<IReadOnlyList<AdminDriverDto>> ListDriversAsync(Guid factoryId, CancellationToken ct = default)
    {
        var assignments = await _db.DriverFactoryAssignments.IgnoreQueryFilters().AsNoTracking()
            .Include(a => a.Driver)
            .Where(a => a.FactoryId == factoryId)
            .OrderBy(a => a.Driver.DriverCode)
            .ToListAsync(ct);

        var avails = await _db.DriverAvailabilities.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId)
            .ToDictionaryAsync(a => a.DriverId, ct);

        var quals = await _db.DriverQualifications.IgnoreQueryFilters().AsNoTracking()
            .Include(q => q.MheType)
            .Where(q => q.FactoryId == factoryId && q.IsActive)
            .ToListAsync(ct);

        return assignments.Select(a =>
        {
            avails.TryGetValue(a.DriverId, out var av);
            var codes = quals.Where(q => q.DriverId == a.DriverId).Select(q => q.MheType.Code).Distinct().ToList();
            return new AdminDriverDto(
                a.DriverId,
                a.Driver.DriverCode,
                a.Driver.DisplayName,
                a.Driver.BadgeNumber,
                a.Driver.IsActive,
                a.IsActive,
                av?.Status.ToSnakeUpper() ?? "OFFLINE",
                av?.IsOnline ?? false,
                codes);
        }).ToList();
    }

    public async Task<AdminDriverDto> CreateDriverAsync(Guid factoryId, UpsertDriverRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var code = req.DriverCode.Trim().ToUpperInvariant();
        if (await _db.Drivers.AnyAsync(d => d.DriverCode == code, ct))
            throw new AppDomainException("DUPLICATE_DRIVER_CODE", $"Driver code '{code}' already exists.", 409);

        var drv = new Driver
        {
            DriverCode = code,
            DisplayName = req.DisplayName.Trim(),
            BadgeNumber = req.BadgeNumber.Trim(),
            IsActive = req.IsActive,
            CreatedAt = utcNow
        };
        _db.Drivers.Add(drv);
        _db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { FactoryId = factoryId, DriverId = drv.Id, IsPrimary = true, IsActive = true, AssignedAt = utcNow });
        _db.DriverAvailabilities.Add(new DriverAvailability { FactoryId = factoryId, DriverId = drv.Id, Status = DriverAvailabilityStatus.Offline, IsOnline = false, UpdatedAt = utcNow });
        await _db.SaveChangesAsync(ct);

        return new(drv.Id, drv.DriverCode, drv.DisplayName, drv.BadgeNumber, drv.IsActive, true, "OFFLINE", false, []);
    }

    public async Task<AdminDriverDto> UpdateDriverAsync(Guid factoryId, Guid driverId, UpsertDriverRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var assign = await _db.DriverFactoryAssignments.IgnoreQueryFilters()
            .Include(a => a.Driver)
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct)
            ?? throw new AppDomainException("DRIVER_NOT_FOUND", "Driver not found in this factory.", 404);

        assign.Driver.DisplayName = req.DisplayName.Trim();
        assign.Driver.BadgeNumber = req.BadgeNumber.Trim();
        assign.Driver.IsActive = req.IsActive;
        assign.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);

        return (await ListDriversAsync(factoryId, ct)).First(d => d.DriverId == driverId);
    }

    public async Task<AdminDriverDto> AddDriverQualificationAsync(Guid factoryId, Guid driverId, AddDriverQualificationRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default)
    {
        var assigned = await _db.DriverFactoryAssignments.IgnoreQueryFilters().AnyAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);
        if (!assigned) throw new AppDomainException("DRIVER_NOT_FOUND", "Driver not assigned to this factory.", 404);

        var mheExists = await _db.MheTypes.IgnoreQueryFilters().AnyAsync(m => m.FactoryId == factoryId && m.Id == req.MheTypeId, ct);
        if (!mheExists) throw new AppDomainException("MHE_TYPE_NOT_FOUND", "MHE type not found in target factory.", 404);

        var existing = await _db.DriverQualifications.IgnoreQueryFilters()
            .FirstOrDefaultAsync(q => q.FactoryId == factoryId && q.DriverId == driverId && q.MheTypeId == req.MheTypeId, ct);

        if (existing is null)
        {
            _db.DriverQualifications.Add(new DriverQualification
            {
                FactoryId = factoryId,
                DriverId = driverId,
                MheTypeId = req.MheTypeId,
                CertificationCode = req.CertificationCode.Trim(),
                ValidFrom = utcNow,
                ValidUntil = req.ValidUntilUtc,
                IsActive = true
            });
        }
        else
        {
            existing.IsActive = true;
            existing.CertificationCode = req.CertificationCode.Trim();
            existing.ValidUntil = req.ValidUntilUtc;
        }

        await _db.SaveChangesAsync(ct);
        return (await ListDriversAsync(factoryId, ct)).First(d => d.DriverId == driverId);
    }

    public async Task<IReadOnlyList<FactoryLocationDto>> ListLocationsAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.FactoryLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId)
            .OrderBy(l => l.Code)
            .Select(l => new FactoryLocationDto(l.Id, l.Code, l.Name, l.LocationType.ToSnakeUpper(), l.ZoneName, l.Latitude, l.Longitude, l.LocalX, l.LocalY, l.IsPickupAllowed, l.IsDropAllowed))
            .ToListAsync(ct);

    public async Task<FactoryLocationDto> CreateLocationAsync(Guid factoryId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await _db.FactoryLocations.IgnoreQueryFilters().AnyAsync(l => l.FactoryId == factoryId && l.Code == code, ct))
            throw new AppDomainException("DUPLICATE_LOCATION_CODE", $"Location code '{code}' already exists.", 409);

        if (!Enum.TryParse<LocationType>(req.LocationType.Replace("_", string.Empty), ignoreCase: true, out var locType))
            throw new AppDomainException("INVALID_LOCATION_TYPE", $"Unsupported location type '{req.LocationType}'.", 400);

        var loc = new FactoryLocation
        {
            FactoryId = factoryId,
            Code = code,
            Name = req.Name.Trim(),
            LocationType = locType,
            ZoneName = req.ZoneName.Trim(),
            Latitude = req.Latitude,
            Longitude = req.Longitude,
            IsPickupAllowed = req.IsPickupAllowed,
            IsDropAllowed = req.IsDropAllowed,
            IsActive = req.IsActive
        };
        _db.FactoryLocations.Add(loc);
        await _db.SaveChangesAsync(ct);
        return new(loc.Id, loc.Code, loc.Name, loc.LocationType.ToSnakeUpper(), loc.ZoneName, loc.Latitude, loc.Longitude, loc.LocalX, loc.LocalY, loc.IsPickupAllowed, loc.IsDropAllowed);
    }

    public async Task<FactoryLocationDto> UpdateLocationAsync(Guid factoryId, Guid locationId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default)
    {
        var loc = await _db.FactoryLocations.IgnoreQueryFilters().FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.Id == locationId, ct)
            ?? throw new AppDomainException("LOCATION_NOT_FOUND", "Factory location not found.", 404);

        if (!Enum.TryParse<LocationType>(req.LocationType.Replace("_", string.Empty), ignoreCase: true, out var locType))
            throw new AppDomainException("INVALID_LOCATION_TYPE", $"Unsupported location type '{req.LocationType}'.", 400);

        loc.Name = req.Name.Trim();
        loc.LocationType = locType;
        loc.ZoneName = req.ZoneName.Trim();
        loc.Latitude = req.Latitude;
        loc.Longitude = req.Longitude;
        loc.IsPickupAllowed = req.IsPickupAllowed;
        loc.IsDropAllowed = req.IsDropAllowed;
        loc.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);
        return new(loc.Id, loc.Code, loc.Name, loc.LocationType.ToSnakeUpper(), loc.ZoneName, loc.Latitude, loc.Longitude, loc.LocalX, loc.LocalY, loc.IsPickupAllowed, loc.IsDropAllowed);
    }

    public async Task<(IReadOnlyList<LiveOperationsRoadNodeDto> Nodes, IReadOnlyList<LiveOperationsRoadEdgeDto> Edges)> GetRoadNetworkAsync(Guid factoryId, CancellationToken ct = default)
    {
        var nodes = await _db.FactoryRoadNodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.FactoryId == factoryId && n.IsActive)
            .OrderBy(n => n.NodeCode)
            .ToListAsync(ct);
        var nodeMap = nodes.ToDictionary(n => n.Id);
        var edges = await _db.FactoryRoadEdges.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .OrderBy(e => e.EdgeCode)
            .ToListAsync(ct);

        return (
            nodes.Select(n => new LiveOperationsRoadNodeDto(n.Id, n.NodeCode, n.Name, n.NodeType.ToSnakeUpper(), n.Latitude, n.Longitude, n.IsRestrictedZone)).ToList(),
            edges.Where(e => nodeMap.ContainsKey(e.StartNodeId) && nodeMap.ContainsKey(e.EndNodeId))
                .Select(e =>
                {
                    var sn = nodeMap[e.StartNodeId];
                    var en = nodeMap[e.EndNodeId];
                    return new LiveOperationsRoadEdgeDto(e.Id, e.EdgeCode, e.StartNodeId, e.EndNodeId, sn.Latitude, sn.Longitude, en.Latitude, en.Longitude, e.DistanceMeters, e.SpeedLimitMps, e.IsOneWay, e.RoadStatus.ToSnakeUpper(), e.IsRestrictedZone);
                }).ToList());
    }

    public async Task<LiveOperationsRoadNodeDto> CreateRoadNodeAsync(Guid factoryId, UpsertRoadNodeRequestDto req, CancellationToken ct = default)
    {
        var code = req.NodeCode.Trim().ToUpperInvariant();
        if (await _db.FactoryRoadNodes.IgnoreQueryFilters().AnyAsync(n => n.FactoryId == factoryId && n.NodeCode == code, ct))
            throw new AppDomainException("DUPLICATE_NODE_CODE", $"Road node '{code}' already exists.", 409);

        if (!Enum.TryParse<RoadNodeType>(req.NodeType.Replace("_", string.Empty), ignoreCase: true, out var nt))
            throw new AppDomainException("INVALID_NODE_TYPE", $"Unsupported road node type '{req.NodeType}'.", 400);

        var node = new FactoryRoadNode
        {
            FactoryId = factoryId,
            NodeCode = code,
            Name = req.Name.Trim(),
            NodeType = nt,
            Latitude = req.Latitude,
            Longitude = req.Longitude,
            IsRestrictedZone = req.IsRestrictedZone,
            IsActive = req.IsActive
        };
        _db.FactoryRoadNodes.Add(node);
        await _db.SaveChangesAsync(ct);
        return new(node.Id, node.NodeCode, node.Name, node.NodeType.ToSnakeUpper(), node.Latitude, node.Longitude, node.IsRestrictedZone);
    }

    public async Task<LiveOperationsRoadEdgeDto> CreateRoadEdgeAsync(Guid factoryId, UpsertRoadEdgeRequestDto req, CancellationToken ct = default)
    {
        var sn = await _db.FactoryRoadNodes.IgnoreQueryFilters().FirstOrDefaultAsync(n => n.FactoryId == factoryId && n.Id == req.StartNodeId, ct)
            ?? throw new AppDomainException("NODE_NOT_FOUND", "Start node not found in target factory.", 404);
        var en = await _db.FactoryRoadNodes.IgnoreQueryFilters().FirstOrDefaultAsync(n => n.FactoryId == factoryId && n.Id == req.EndNodeId, ct)
            ?? throw new AppDomainException("NODE_NOT_FOUND", "End node not found in target factory.", 404);

        var code = req.EdgeCode.Trim().ToUpperInvariant();
        if (await _db.FactoryRoadEdges.IgnoreQueryFilters().AnyAsync(e => e.FactoryId == factoryId && e.EdgeCode == code, ct))
            throw new AppDomainException("DUPLICATE_EDGE_CODE", $"Road edge '{code}' already exists.", 409);

        if (!Enum.TryParse<RoadType>(req.RoadType.Replace("_", string.Empty), ignoreCase: true, out var rt))
            throw new AppDomainException("INVALID_ROAD_TYPE", $"Unsupported road type '{req.RoadType}'.", 400);
        if (!Enum.TryParse<RoadStatus>(req.RoadStatus.Replace("_", string.Empty), ignoreCase: true, out var rs))
            throw new AppDomainException("INVALID_ROAD_STATUS", $"Unsupported road status '{req.RoadStatus}'.", 400);

        var dist = GeoMath.HaversineMeters(sn.Latitude, sn.Longitude, en.Latitude, en.Longitude);
        var edge = new FactoryRoadEdge
        {
            FactoryId = factoryId,
            StartNodeId = sn.Id,
            EndNodeId = en.Id,
            EdgeCode = code,
            DistanceMeters = Math.Max(0.1, Math.Round(dist, 2)),
            RoadType = rt,
            IsOneWay = req.IsOneWay,
            RoadStatus = rs,
            IsRestrictedZone = req.IsRestrictedZone,
            MaxWeightKg = req.MaxWeightKg,
            MaxHeightMeters = req.MaxHeightMeters,
            MaxWidthMeters = req.MaxWidthMeters,
            AllowedMheTypeCodesJson = req.AllowedMheTypeCodes is { Count: > 0 } ? JsonSerializer.Serialize(req.AllowedMheTypeCodes) : null,
            SpeedLimitMps = req.SpeedLimitMps
        };
        _db.FactoryRoadEdges.Add(edge);
        await _db.SaveChangesAsync(ct);
        return new(edge.Id, edge.EdgeCode, edge.StartNodeId, edge.EndNodeId, sn.Latitude, sn.Longitude, en.Latitude, en.Longitude, edge.DistanceMeters, edge.SpeedLimitMps, edge.IsOneWay, edge.RoadStatus.ToSnakeUpper(), edge.IsRestrictedZone);
    }

    public async Task<LiveOperationsRoadEdgeDto> UpdateRoadEdgeAsync(Guid factoryId, Guid edgeId, UpsertRoadEdgeRequestDto req, CancellationToken ct = default)
    {
        var edge = await _db.FactoryRoadEdges.IgnoreQueryFilters().Include(e => e.StartNode).Include(e => e.EndNode).FirstOrDefaultAsync(e => e.FactoryId == factoryId && e.Id == edgeId, ct)
            ?? throw new AppDomainException("EDGE_NOT_FOUND", "Road edge not found.", 404);

        if (!Enum.TryParse<RoadStatus>(req.RoadStatus.Replace("_", string.Empty), ignoreCase: true, out var rs))
            throw new AppDomainException("INVALID_ROAD_STATUS", $"Unsupported road status '{req.RoadStatus}'.", 400);

        edge.SpeedLimitMps = req.SpeedLimitMps;
        edge.IsOneWay = req.IsOneWay;
        edge.RoadStatus = rs;
        edge.IsRestrictedZone = req.IsRestrictedZone;
        await _db.SaveChangesAsync(ct);
        return new(edge.Id, edge.EdgeCode, edge.StartNodeId, edge.EndNodeId, edge.StartNode.Latitude, edge.StartNode.Longitude, edge.EndNode.Latitude, edge.EndNode.Longitude, edge.DistanceMeters, edge.SpeedLimitMps, edge.IsOneWay, edge.RoadStatus.ToSnakeUpper(), edge.IsRestrictedZone);
    }

    public async Task<RoadNetworkValidationDto> ValidateRoadNetworkAsync(Guid factoryId, CancellationToken ct = default)
    {
        var nodes = await _db.FactoryRoadNodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.FactoryId == factoryId && n.IsActive)
            .ToListAsync(ct);
        var edges = await _db.FactoryRoadEdges.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .ToListAsync(ct);
        var locations = await _db.FactoryLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.IsActive)
            .ToListAsync(ct);

        var openEdges = edges.Where(e => e.RoadStatus == RoadStatus.Open).ToList();
        var degreeMap = nodes.ToDictionary(n => n.Id, _ => 0);
        var outMap = nodes.ToDictionary(n => n.Id, _ => 0);

        foreach (var e in openEdges)
        {
            if (degreeMap.ContainsKey(e.StartNodeId))
            {
                degreeMap[e.StartNodeId]++;
                outMap[e.StartNodeId]++;
            }
            if (degreeMap.ContainsKey(e.EndNodeId))
            {
                degreeMap[e.EndNodeId]++;
                if (!e.IsOneWay) outMap[e.EndNodeId]++;
            }
        }

        var disconnected = nodes.Where(n => degreeMap[n.Id] == 0).Select(n => n.NodeCode).ToList();
        var deadEnds = nodes.Where(n => degreeMap[n.Id] > 0 && outMap[n.Id] == 0).Select(n => n.NodeCode).ToList();

        var farLocations = locations
            .Where(loc => nodes.Count == 0 || !nodes.Any(n => GeoMath.HaversineMeters(loc.Latitude, loc.Longitude, n.Latitude, n.Longitude) <= 85.0))
            .Select(loc => loc.Code)
            .ToList();

        var isHealthy = nodes.Count > 0 && openEdges.Count > 0 && disconnected.Count == 0 && farLocations.Count == 0;
        return new RoadNetworkValidationDto(factoryId, nodes.Count, edges.Count, openEdges.Count, disconnected, deadEnds, farLocations, isHealthy);
    }

    public async Task<IReadOnlyList<ProvisionedContextSummaryDto>> ListProvisionedContextsAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.ProvisionedContexts.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.FactoryId == factoryId)
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new ProvisionedContextSummaryDto(
                p.Id,
                p.FactoryId,
                p.ContextType.ToSnakeUpper(),
                p.AdminRole.HasValue ? p.AdminRole.Value.ToSnakeUpper() : null,
                p.DriverId,
                p.DeviceOrStationCode,
                p.TokenKeyId,
                p.IsRevoked,
                p.ExpiresAt,
                p.CreatedAt))
            .ToListAsync(ct);

    private static AdminFactoryDto MapFactory(Factory f)
    {
        var cfg = f.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = f.Id };
        return new AdminFactoryDto(
            f.Id,
            f.Code,
            f.Name,
            f.Timezone,
            f.CenterLatitude,
            f.CenterLongitude,
            f.GeofenceRadiusMeters,
            f.IsActive,
            new FactoryDispatchConfigDto(
                cfg.InitialRadiusMeters,
                cfg.RadiusIncrementMeters,
                cfg.ExpansionIntervalSeconds,
                cfg.MaxRadiusMeters,
                cfg.ScheduledReleaseLeadMinutes,
                cfg.ScheduledBookingGraceMinutes,
                cfg.OtpTtlSeconds,
                cfg.OtpMaxAttempts,
                cfg.DelayThresholdSeconds,
                cfg.RouteDeviationThresholdMeters,
                cfg.RouteDeviationConsecutivePoints,
                cfg.StaleLocationThresholdSeconds,
                cfg.DriverHeartbeatTtlSeconds,
                cfg.ReNotifyAfterRejection,
                cfg.RequireEmployeeDeliveryConfirmation,
                cfg.OtpResendCooldownSeconds,
                cfg.OtpLockoutSeconds,
                cfg.PickupGeofenceRadiusMeters,
                cfg.DeliveryGeofenceRadiusMeters,
                cfg.ArrivalMaxGpsAccuracyMeters,
                cfg.ArrivalMaxGpsAgeSeconds),
            f.CreatedAt,
            f.IsPilot);
    }
}
