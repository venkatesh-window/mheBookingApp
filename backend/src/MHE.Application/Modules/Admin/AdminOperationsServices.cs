using System.Diagnostics;
using System.Globalization;
using System.Text;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Admin;

public sealed class AdminDashboardService
{
    private static readonly DateTimeOffset ProcessStartedUtc = DateTimeOffset.UtcNow;

    private readonly IAdminOperationsRepository _repo;
    private readonly AdminAccessGuard _guard;
    private readonly IClock _clock;

    public AdminDashboardService(
        IAdminOperationsRepository repo,
        AdminAccessGuard guard,
        IClock clock)
    {
        _repo = repo;
        _guard = guard;
        _clock = clock;
    }

    public async Task<AdminDashboardSummaryDto> GetDashboardAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "VIEW_DASHBOARD",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        return await _repo.GetDashboardSummaryAsync(targetFactoryId, _clock.UtcNow, ct);
    }

    public async Task<LiveOperationsMapDto> GetLiveOperationsMapAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "VIEW_LIVE_OPERATIONS_MAP",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        return await _repo.GetLiveOperationsMapAsync(targetFactoryId, _clock.UtcNow, ct);
    }

    public async Task<IReadOnlyList<AuditLogEntryDto>> GetAuditLogsAsync(
        Guid? factoryId,
        string? action,
        string? actorType,
        string? entityType,
        string? outcome,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "VIEW_AUDIT_LOGS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        return await _repo.GetAuditLogsAsync(
            targetFactoryId,
            action,
            actorType,
            entityType,
            outcome,
            fromUtc,
            toUtc,
            Math.Max(1, page),
            Math.Clamp(pageSize, 1, 200),
            ct);
    }

    public async Task<SystemHealthMetricsDto> GetSystemHealthMetricsAsync(bool redisEnabled, string envName, CancellationToken ct = default)
    {
        await _guard.EnsureRoleOnlyAsync(
            "VIEW_SYSTEM_HEALTH",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        var uptime = Math.Max(0.0, (_clock.UtcNow - ProcessStartedUtc).TotalSeconds);
        return await _repo.GetSystemHealthMetricsAsync(_clock.UtcNow, uptime, redisEnabled, envName, ct);
    }
}

public sealed class AdminReportsService
{
    private readonly IAdminOperationsRepository _repo;
    private readonly AdminAccessGuard _guard;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public AdminReportsService(
        IAdminOperationsRepository repo,
        AdminAccessGuard guard,
        IClock clock,
        IAuditLogger audit)
    {
        _repo = repo;
        _guard = guard;
        _clock = clock;
        _audit = audit;
    }

    public async Task<AnalyticsReportDto> GetAnalyticsAsync(
        Guid? factoryId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "VIEW_ANALYTICS_REPORTS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        var now = _clock.UtcNow;
        var end = (toUtc ?? now).ToUniversalTime();
        var start = (fromUtc ?? end.AddHours(-24)).ToUniversalTime();

        if (end <= start)
            throw new AppDomainException("INVALID_DATE_RANGE", "'toUtc' must be strictly later than 'fromUtc'.", 400);

        return await _repo.GetAnalyticsReportAsync(targetFactoryId, start, end, now, ct);
    }

    public async Task<(string FileName, string CsvContent)> ExportCsvAsync(
        Guid? factoryId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        CancellationToken ct = default)
    {
        var report = await GetAnalyticsAsync(factoryId, fromUtc, toUtc, ct);

        await _audit.LogAsync(
            report.FactoryId,
            ActorType.FactoryAdmin,
            _guard.CurrentActorLabel,
            "ANALYTICS_CSV_EXPORTED",
            "AnalyticsReport",
            report.FactoryId.ToString(),
            metadata: new { fromUtc = report.FromUtc, toUtc = report.ToUtc, report.TotalBookings },
            ct: ct);

        var sb = new StringBuilder();
        sb.AppendLine("Section,Identifier,Label,Metric1,Metric2,Metric3");
        sb.AppendLine($"SUMMARY,{CsvSafe(report.FactoryId.ToString())},Bookings Summary,Total={report.TotalBookings},Completed={report.CompletedBookings},CompletionRate={report.CompletionRatePercent:F2}%");
        sb.AppendLine($"SUMMARY,{CsvSafe(report.FactoryId.ToString())},Dispatch & Fleet,AvgDispatchSec={report.AverageDispatchSearchSeconds:F1},AvgTripSec={report.AverageTripDurationSeconds:F1},OverallUtilization={report.OverallMheUtilizationPercent:F2}%");
        sb.AppendLine($"SUMMARY,{CsvSafe(report.FactoryId.ToString())},Quality & Alerts,Deviations={report.RouteDeviationCount},OtpLockouts={report.OtpLockoutCount},DelayReports={report.DelayReportCount}");

        foreach (var asset in report.AssetUtilization)
        {
            sb.AppendLine($"ASSET_UTILIZATION,{CsvSafe(asset.AssetNumber)},{CsvSafe(asset.MheTypeCode)},AssignedSec={asset.AssignedOperatingSeconds.ToString("F1", CultureInfo.InvariantCulture)},WindowSec={asset.AvailableWindowSeconds.ToString("F1", CultureInfo.InvariantCulture)},UtilizationPct={asset.UtilizationPercent.ToString("F2", CultureInfo.InvariantCulture)}");
        }

        foreach (var drv in report.DriverPerformance)
        {
            sb.AppendLine($"DRIVER_PERFORMANCE,{CsvSafe(drv.DriverCode)},{CsvSafe(drv.DisplayName)},CompletedTrips={drv.CompletedTrips},AssignedSec={drv.TotalAssignedSeconds.ToString("F1", CultureInfo.InvariantCulture)},Deviations={drv.DeviationCount}");
        }

        var fileName = $"mhe-analytics-{report.FactoryId:N}-{report.FromUtc:yyyyMMddHHmm}-{report.ToUtc:yyyyMMddHHmm}.csv";
        return (fileName, sb.ToString());
    }

    private static string CsvSafe(string? raw)
    {
        var val = (raw ?? string.Empty).Replace("\r", " ").Replace("\n", " ");
        if (val.Length > 0 && val[0] is '=' or '+' or '-' or '@' or '\t')
        {
            val = "'" + val;
        }
        return $"\"{val.Replace("\"", "\"\"")}\"";
    }
}

public sealed class AdminCrudService
{
    private readonly IAdminOperationsRepository _repo;
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly AdminAccessGuard _guard;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public AdminCrudService(
        IAdminOperationsRepository repo,
        IFactoryRoadGraphRepository roadGraphRepo,
        AdminAccessGuard guard,
        IClock clock,
        IAuditLogger audit)
    {
        _repo = repo;
        _roadGraphRepo = roadGraphRepo;
        _guard = guard;
        _clock = clock;
        _audit = audit;
    }

    public async Task<IReadOnlyList<AdminFactoryDto>> ListFactoriesAsync(Guid? scopedFactoryId, CancellationToken ct = default)
    {
        await _guard.EnsureRoleOnlyAsync(
            "LIST_FACTORIES",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        return await _repo.ListFactoriesAsync(scopedFactoryId, ct);
    }

    public async Task<AdminFactoryDto> CreateFactoryAsync(CreateFactoryRequestDto req, CancellationToken ct = default)
    {
        await _guard.EnsureRoleOnlyAsync("CREATE_FACTORY", ct, AdminRole.SuperAdmin);
        ValidateCoordinates(req.CenterLatitude, req.CenterLongitude);
        if (req.GeofenceRadiusMeters <= 0)
            throw new AppDomainException("INVALID_GEOFENCE", "Factory geofence radius must be positive.", 400);

        var created = await _repo.CreateFactoryAsync(req, _clock.UtcNow, ct);
        await _audit.LogAsync(created.Id, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "FACTORY_CREATED", "Factory", created.Id.ToString(), metadata: new { created.Code }, ct: ct);
        return created;
    }

    public async Task<AdminFactoryDto> UpdateFactoryAsync(Guid factoryId, UpdateFactoryRequestDto req, CancellationToken ct = default)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "UPDATE_FACTORY",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin);

        ValidateCoordinates(req.CenterLatitude, req.CenterLongitude);
        if (req.GeofenceRadiusMeters <= 0)
            throw new AppDomainException("INVALID_GEOFENCE", "Factory geofence radius must be positive.", 400);

        var updated = await _repo.UpdateFactoryAsync(targetFactoryId, req, _clock.UtcNow, ct);
        await _audit.LogAsync(targetFactoryId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "FACTORY_UPDATED", "Factory", targetFactoryId.ToString(), metadata: new { updated.Name, updated.IsActive }, ct: ct);
        return updated;
    }

    public async Task<IReadOnlyList<AdminMheTypeDto>> ListMheTypesAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "LIST_MHE_TYPES", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        return await _repo.ListMheTypesAsync(fId, ct);
    }

    public async Task<AdminMheTypeDto> CreateMheTypeAsync(Guid? factoryId, UpsertMheTypeRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_MHE_TYPE", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (req.DefaultSpeedMps <= 0 || req.MaxCapacityKg < req.MinCapacityKg)
            throw new AppDomainException("INVALID_MHE_TYPE", "Invalid capacity bounds or default speed.", 400);

        var res = await _repo.CreateMheTypeAsync(fId, req, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "MHE_TYPE_CREATED", "MheType", res.Id.ToString(), metadata: new { res.Code }, ct: ct);
        return res;
    }

    public async Task<AdminMheTypeDto> UpdateMheTypeAsync(Guid? factoryId, Guid mheTypeId, UpsertMheTypeRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "UPDATE_MHE_TYPE", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (req.DefaultSpeedMps <= 0 || req.MaxCapacityKg < req.MinCapacityKg)
            throw new AppDomainException("INVALID_MHE_TYPE", "Invalid capacity bounds or default speed.", 400);

        var res = await _repo.UpdateMheTypeAsync(fId, mheTypeId, req, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "MHE_TYPE_UPDATED", "MheType", res.Id.ToString(), metadata: new { res.Code, res.IsActive }, ct: ct);
        return res;
    }

    public async Task<IReadOnlyList<AdminMheAssetDto>> ListMheAssetsAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "LIST_MHE_ASSETS", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        return await _repo.ListMheAssetsAsync(fId, ct);
    }

    public async Task<AdminMheAssetDto> CreateMheAssetAsync(Guid? factoryId, UpsertMheAssetRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_MHE_ASSET", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (req.CapacityKg <= 0)
            throw new AppDomainException("INVALID_MHE_CAPACITY", "MHE capacity must be positive.", 400);

        var res = await _repo.CreateMheAssetAsync(fId, req, _clock.UtcNow, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "MHE_ASSET_CREATED", "MheAsset", res.Id.ToString(), metadata: new { res.AssetNumber }, ct: ct);
        return res;
    }

    public async Task<AdminMheAssetDto> UpdateMheAssetStatusAsync(Guid? factoryId, Guid assetId, UpdateMheStatusRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "UPDATE_MHE_STATUS", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (!Enum.TryParse<MheOperationalStatus>(req.OperationalStatus.Replace("_", string.Empty), ignoreCase: true, out var parsed))
            throw new AppDomainException("INVALID_MHE_STATUS", $"Unsupported MHE operational status '{req.OperationalStatus}'.", 400);

        var res = await _repo.UpdateMheAssetStatusAsync(fId, assetId, parsed, _clock.UtcNow, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "MHE_ASSET_STATUS_CHANGED", "MheAsset", assetId.ToString(), metadata: new { status = parsed.ToSnakeUpper() }, ct: ct);
        return res;
    }

    public async Task<IReadOnlyList<AdminDriverDto>> ListDriversAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "LIST_DRIVERS", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        return await _repo.ListDriversAsync(fId, ct);
    }

    public async Task<AdminDriverDto> CreateDriverAsync(Guid? factoryId, UpsertDriverRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_DRIVER", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        var res = await _repo.CreateDriverAsync(fId, req, _clock.UtcNow, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "DRIVER_CREATED", "Driver", res.DriverId.ToString(), metadata: new { res.DriverCode }, ct: ct);
        return res;
    }

    public async Task<AdminDriverDto> UpdateDriverAsync(Guid? factoryId, Guid driverId, UpsertDriverRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "UPDATE_DRIVER", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        var res = await _repo.UpdateDriverAsync(fId, driverId, req, _clock.UtcNow, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "DRIVER_UPDATED", "Driver", driverId.ToString(), metadata: new { res.DisplayName, res.IsActive }, ct: ct);
        return res;
    }

    public async Task<AdminDriverDto> AddDriverQualificationAsync(Guid? factoryId, Guid driverId, AddDriverQualificationRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "ADD_DRIVER_QUALIFICATION", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        var res = await _repo.AddDriverQualificationAsync(fId, driverId, req, _clock.UtcNow, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "DRIVER_QUALIFICATION_ADDED", "Driver", driverId.ToString(), metadata: new { req.MheTypeId, req.CertificationCode }, ct: ct);
        return res;
    }

    public async Task<IReadOnlyList<FactoryLocationDto>> ListLocationsAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "LIST_LOCATIONS", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        return await _repo.ListLocationsAsync(fId, ct);
    }

    public async Task<FactoryLocationDto> CreateLocationAsync(Guid? factoryId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_LOCATION", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        ValidateCoordinates(req.Latitude, req.Longitude);
        var res = await _repo.CreateLocationAsync(fId, req, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "FACTORY_LOCATION_CREATED", "FactoryLocation", res.Id.ToString(), metadata: new { res.Code }, ct: ct);
        return res;
    }

    public async Task<FactoryLocationDto> UpdateLocationAsync(Guid? factoryId, Guid locationId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "UPDATE_LOCATION", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        ValidateCoordinates(req.Latitude, req.Longitude);
        var res = await _repo.UpdateLocationAsync(fId, locationId, req, ct);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "FACTORY_LOCATION_UPDATED", "FactoryLocation", res.Id.ToString(), metadata: new { res.Code }, ct: ct);
        return res;
    }

    public async Task<object> GetRoadNetworkAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "VIEW_ROAD_NETWORK", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        var (nodes, edges) = await _repo.GetRoadNetworkAsync(fId, ct);
        return new { factoryId = fId, nodes, edges };
    }

    public async Task<LiveOperationsRoadNodeDto> CreateRoadNodeAsync(Guid? factoryId, UpsertRoadNodeRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_ROAD_NODE", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        ValidateCoordinates(req.Latitude, req.Longitude);
        var res = await _repo.CreateRoadNodeAsync(fId, req, ct);
        _roadGraphRepo.InvalidateCache(fId);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "ROAD_NODE_CREATED", "FactoryRoadNode", res.Id.ToString(), metadata: new { res.NodeCode }, ct: ct);
        return res;
    }

    public async Task<LiveOperationsRoadEdgeDto> CreateRoadEdgeAsync(Guid? factoryId, UpsertRoadEdgeRequestDto req, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "CREATE_ROAD_EDGE", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (req.StartNodeId == req.EndNodeId)
            throw new AppDomainException("SELF_LOOP_NOT_ALLOWED", "Road edge cannot connect a node to itself.", 400);
        if (req.SpeedLimitMps <= 0)
            throw new AppDomainException("INVALID_SPEED_LIMIT", "Road speed limit must be positive.", 400);

        var res = await _repo.CreateRoadEdgeAsync(fId, req, ct);
        _roadGraphRepo.InvalidateCache(fId);
        await _audit.LogAsync(fId, ActorType.FactoryAdmin, _guard.CurrentActorLabel, "ROAD_EDGE_CREATED", "FactoryRoadEdge", res.Id.ToString(), metadata: new { res.EdgeCode }, ct: ct);
        return res;
    }

    public async Task<RoadNetworkValidationDto> ValidateRoadNetworkAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "VALIDATE_ROAD_NETWORK", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);
        return await _repo.ValidateRoadNetworkAsync(fId, ct);
    }

    public async Task<IReadOnlyList<ProvisionedContextSummaryDto>> ListProvisionedContextsAsync(Guid? factoryId, CancellationToken ct = default)
    {
        var fId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "LIST_PROVISIONED_CONTEXTS", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin);
        return await _repo.ListProvisionedContextsAsync(fId, ct);
    }

    private static void ValidateCoordinates(double lat, double lon)
    {
        if (!GeoMath.IsValidCoordinate(lat, lon))
            throw new AppDomainException("INVALID_COORDINATES", "Latitude must be [-90,90] and longitude [-180,180].", 400);
    }
}
