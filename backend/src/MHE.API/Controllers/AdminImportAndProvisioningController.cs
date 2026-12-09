using System.Text;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Imports;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin")]
public sealed class AdminController : ControllerBase
{
    private readonly DataImportService _importService;
    private readonly IProvisioningRepository _provisioningRepo;
    private readonly IFactoryRepository _factories;
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly IContextTokenService _tokenService;
    private readonly ICurrentFactoryContext _context;
    private readonly IOptions<ContextAuthOptions> _authOptions;
    private readonly MheDbContext _db;
    private readonly IClock _clock;
    private readonly AdminAccessGuard _guard;

    public AdminController(
        DataImportService importService,
        IProvisioningRepository provisioningRepo,
        IFactoryRepository factories,
        IFactoryRoadGraphRepository roadGraphRepo,
        IContextTokenService tokenService,
        ICurrentFactoryContext context,
        IOptions<ContextAuthOptions> authOptions,
        MheDbContext db,
        IClock clock,
        AdminAccessGuard guard)
    {
        _importService = importService;
        _provisioningRepo = provisioningRepo;
        _factories = factories;
        _roadGraphRepo = roadGraphRepo;
        _tokenService = tokenService;
        _context = context;
        _authOptions = authOptions;
        _db = db;
        _clock = clock;
        _guard = guard;
    }

    [HttpPost("import/{datasetType}")]
    [Consumes("application/json", "text/csv", "multipart/form-data")]
    public async Task<ActionResult<ImportResultDto>> ImportDataset(
        string datasetType,
        [FromQuery] string format = "json",
        [FromQuery] bool dryRun = false,
        [FromQuery] Guid? factoryId = null,
        CancellationToken ct = default)
    {
        await _guard.EnsureRoleOnlyAsync("IMPORT_DATASET", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager);
        if (!Enum.TryParse<ImportDatasetType>(datasetType.Replace("-", string.Empty).Replace("_", string.Empty), ignoreCase: true, out var parsedType))
            throw new AppDomainException("INVALID_DATASET_TYPE", $"Unsupported dataset '{datasetType}'.", 400);

        if (!Enum.TryParse<ImportFormat>(format, ignoreCase: true, out var parsedFormat))
            throw new AppDomainException("INVALID_IMPORT_FORMAT", $"Unsupported format '{format}'. Use csv or json.", 400);

        Stream payloadStream;
        bool disposeStream = false;

        if (Request.HasFormContentType && Request.Form.Files.Count > 0)
        {
            payloadStream = Request.Form.Files[0].OpenReadStream();
            disposeStream = true;
        }
        else
        {
            payloadStream = Request.Body;
        }

        try
        {
            var result = await _importService.ImportAsync(parsedType, parsedFormat, payloadStream, dryRun, factoryId, ct);
            return result.RejectedRows > 0 && !dryRun ? UnprocessableEntity(result) : Ok(result);
        }
        finally
        {
            if (disposeStream)
                await payloadStream.DisposeAsync();
        }
    }

    [HttpPost("provisioning/contexts")]
    public async Task<ActionResult<ProvisionTokenResponseDto>> ProvisionContext(
        [FromBody] ProvisionTokenRequestDto request,
        CancellationToken ct)
    {
        await _guard.EnsureSuperAdminOrFactoryAdminAsync(request.FactoryId, "PROVISION_CONTEXT", ct);

        if (!Enum.TryParse<ContextType>(request.ContextType.Replace("_", string.Empty), ignoreCase: true, out var parsedCtxType))
            throw new AppDomainException("INVALID_CONTEXT_TYPE", $"Invalid context type '{request.ContextType}'.", 400);

        AdminRole? parsedAdminRole = null;
        if (parsedCtxType == ContextType.FactoryAdmin)
        {
            if (string.IsNullOrWhiteSpace(request.AdminRole))
            {
                parsedAdminRole = AdminRole.FactoryAdmin;
            }
            else if (Enum.TryParse<AdminRole>(request.AdminRole.Replace("_", string.Empty), ignoreCase: true, out var r))
            {
                if (r == AdminRole.SuperAdmin && _context.AdminRole != AdminRole.SuperAdmin)
                    throw new AppDomainException("INSUFFICIENT_ADMIN_ROLE", "Only Super Admin may provision Super Admin contexts.", 403);
                parsedAdminRole = r;
            }
            else
            {
                throw new AppDomainException("INVALID_ADMIN_ROLE", $"Invalid admin role '{request.AdminRole}'.", 400);
            }
        }

        var factory = await _db.Factories.IgnoreQueryFilters().FirstOrDefaultAsync(f => f.Id == request.FactoryId && f.IsActive, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Target factory does not exist or is inactive.", 404);

        if (parsedCtxType == ContextType.DriverPortal)
        {
            if (!request.DriverId.HasValue)
                throw new AppDomainException("DRIVER_ID_REQUIRED", "DriverId is required when provisioning a DRIVER_PORTAL token.", 400);

            var assigned = await _db.DriverFactoryAssignments.IgnoreQueryFilters()
                .AnyAsync(a => a.FactoryId == factory.Id && a.DriverId == request.DriverId.Value && a.IsActive, ct);
            if (!assigned)
                throw new AppDomainException("DRIVER_NOT_ASSIGNED_TO_FACTORY", "Driver is not actively assigned to the target factory.", 400);
        }

        var now = _clock.UtcNow;
        var hours = request.ExpiresInHours ?? _authOptions.Value.DefaultTokenHours;
        var expiresAt = hours > 0 ? now.AddHours(hours) : (DateTimeOffset?)null;
        var contextId = Guid.NewGuid();
        var stationCode = string.IsNullOrWhiteSpace(request.DeviceOrStationCode)
            ? $"{parsedCtxType.ToString().ToUpperInvariant()}-{contextId.ToString("N")[..6]}"
            : request.DeviceOrStationCode.Trim();

        var tokenPayload = new TokenPayload(
            contextId,
            factory.Id,
            parsedCtxType,
            request.DriverId,
            stationCode,
            _authOptions.Value.KeyId,
            now,
            expiresAt,
            parsedAdminRole);

        var rawToken = _tokenService.IssueSignedToken(tokenPayload);
        var tokenHash = _tokenService.ComputeTokenHash(rawToken);

        await _provisioningRepo.AddContextAsync(new ProvisionedContext
        {
            Id = contextId,
            FactoryId = factory.Id,
            ContextType = parsedCtxType,
            AdminRole = parsedAdminRole,
            DriverId = request.DriverId,
            DeviceOrStationCode = stationCode,
            TokenKeyId = _authOptions.Value.KeyId,
            TokenHash = tokenHash,
            IsRevoked = false,
            ExpiresAt = expiresAt,
            CreatedAt = now
        }, ct);

        return Created(string.Empty, new ProvisionTokenResponseDto(
            contextId,
            factory.Id,
            parsedCtxType.ToSnakeUpper(),
            request.DriverId,
            stationCode,
            rawToken,
            expiresAt,
            parsedAdminRole?.ToSnakeUpper()));
    }

    [HttpDelete("provisioning/contexts/{contextId:guid}")]
    public async Task<IActionResult> RevokeContext(Guid contextId, [FromQuery] Guid? factoryId, CancellationToken ct)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "REVOKE_CONTEXT", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin);
        await _provisioningRepo.RevokeContextAsync(targetFactoryId, contextId, ct);
        return NoContent();
    }

    [HttpPut("factories/{factoryId:guid}/dispatch-config")]
    public async Task<ActionResult<FactoryDispatchConfigDto>> UpdateDispatchConfig(
        Guid factoryId,
        [FromBody] FactoryDispatchConfigDto dto,
        CancellationToken ct)
    {
        await _guard.AuthorizeAndResolveFactoryAsync(factoryId, "UPDATE_DISPATCH_CONFIG", ct, AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        if (dto.InitialRadiusMeters <= 0 || dto.RadiusIncrementMeters <= 0 || dto.ExpansionIntervalSeconds <= 0 || dto.MaxRadiusMeters < dto.InitialRadiusMeters)
            throw new AppDomainException("INVALID_DISPATCH_CONFIG", "Invalid radius or interval bounds.", 400);

        if (dto.OtpTtlSeconds is < 30 or > 1800 || dto.OtpMaxAttempts is < 1 or > 10 || dto.OtpResendCooldownSeconds is < 5 or > 600 || dto.OtpLockoutSeconds is < 30 or > 3600)
            throw new AppDomainException("INVALID_DISPATCH_CONFIG", "Invalid OTP TTL, max attempts, cooldown, or lockout bounds.", 400);

        if (dto.PickupGeofenceRadiusMeters <= 0 || dto.DeliveryGeofenceRadiusMeters <= 0 || dto.ArrivalMaxGpsAccuracyMeters <= 0 || dto.ArrivalMaxGpsAgeSeconds <= 0)
            throw new AppDomainException("INVALID_DISPATCH_CONFIG", "Invalid geofence or GPS threshold bounds.", 400);

        var config = await _db.FactoryDispatchConfigs.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.FactoryId == factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Factory dispatch config not found.", 404);

        config.InitialRadiusMeters = dto.InitialRadiusMeters;
        config.RadiusIncrementMeters = dto.RadiusIncrementMeters;
        config.ExpansionIntervalSeconds = dto.ExpansionIntervalSeconds;
        config.MaxRadiusMeters = dto.MaxRadiusMeters;
        config.ScheduledReleaseLeadMinutes = dto.ScheduledReleaseLeadMinutes;
        config.ScheduledBookingGraceMinutes = dto.ScheduledBookingGraceMinutes;
        config.OtpTtlSeconds = dto.OtpTtlSeconds;
        config.OtpMaxAttempts = dto.OtpMaxAttempts;
        config.OtpResendCooldownSeconds = dto.OtpResendCooldownSeconds;
        config.OtpLockoutSeconds = dto.OtpLockoutSeconds;
        config.PickupGeofenceRadiusMeters = dto.PickupGeofenceRadiusMeters;
        config.DeliveryGeofenceRadiusMeters = dto.DeliveryGeofenceRadiusMeters;
        config.ArrivalMaxGpsAccuracyMeters = dto.ArrivalMaxGpsAccuracyMeters;
        config.ArrivalMaxGpsAgeSeconds = dto.ArrivalMaxGpsAgeSeconds;
        config.DelayThresholdSeconds = dto.DelayThresholdSeconds;
        config.RouteDeviationThresholdMeters = dto.RouteDeviationThresholdMeters;
        config.RouteDeviationConsecutivePoints = dto.RouteDeviationConsecutivePoints;
        config.StaleLocationThresholdSeconds = dto.StaleLocationThresholdSeconds;
        config.DriverHeartbeatTtlSeconds = dto.DriverHeartbeatTtlSeconds;
        config.ReNotifyAfterRejection = dto.ReNotifyAfterRejection;
        config.RequireEmployeeDeliveryConfirmation = dto.RequireEmployeeDeliveryConfirmation;
        config.UpdatedAt = _clock.UtcNow;

        await _factories.UpdateDispatchConfigAsync(config, ct);
        return Ok(dto);
    }

    [HttpPatch("road-edges/{edgeId:guid}/status")]
    public async Task<IActionResult> UpdateRoadEdgeStatus(
        Guid edgeId,
        [FromQuery] Guid? factoryId,
        [FromBody] RoadEdgeStatusUpdateDto dto,
        CancellationToken ct)
    {
        var targetFactoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            factoryId,
            "UPDATE_ROAD_EDGE_STATUS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager);

        if (!Enum.TryParse<RoadStatus>(dto.RoadStatus, ignoreCase: true, out var status))
            throw new AppDomainException("INVALID_ROAD_STATUS", $"Invalid road status '{dto.RoadStatus}'.", 400);

        var updated = await _roadGraphRepo.UpdateEdgeStatusAsync(targetFactoryId, edgeId, status, ct);
        if (!updated) return NotFound();

        return Ok(new { edgeId, roadStatus = status.ToSnakeUpper() });
    }

    [HttpGet("import/history")]
    public async Task<IActionResult> GetImportHistory([FromQuery] Guid? factoryId, CancellationToken ct)
    {
        var targetFactoryId = _context.HasFactoryScope ? _context.FactoryId : factoryId;
        var query = _db.DataImportJobs.IgnoreQueryFilters().AsNoTracking();
        if (targetFactoryId.HasValue)
            query = query.Where(j => j.FactoryId == targetFactoryId.Value);

        var rows = await query
            .OrderByDescending(j => j.CreatedAt)
            .Take(50)
            .Select(j => new
            {
                j.Id,
                j.FactoryId,
                j.DatasetType,
                j.Format,
                j.Status,
                j.TotalRows,
                j.AcceptedRows,
                j.RejectedRows,
                j.CreatedAt,
                j.CompletedAt
            })
            .ToListAsync(ct);

        var list = rows.Select(j => new
        {
            j.Id,
            j.FactoryId,
            DatasetType = j.DatasetType.ToSnakeUpper(),
            Format = j.Format.ToSnakeUpper(),
            Status = j.Status.ToSnakeUpper(),
            j.TotalRows,
            j.AcceptedRows,
            j.RejectedRows,
            j.CreatedAt,
            j.CompletedAt
        });

        return Ok(list);
    }
}
