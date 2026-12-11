using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Application.Modules.Dispatch;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/open")]
public sealed class OpenAccessController : ControllerBase
{
    private readonly MheDbContext _db;
    private readonly IOptions<ContextAuthOptions> _authOptions;
    private readonly IDispatchWakeupSignal _wakeup;

    public OpenAccessController(
        MheDbContext db,
        IOptions<ContextAuthOptions> authOptions,
        IDispatchWakeupSignal wakeup)
    {
        _db = db;
        _authOptions = authOptions;
        _wakeup = wakeup;
    }

    [HttpGet("bootstrap")]
    public async Task<ActionResult<OpenBootstrapDto>> GetBootstrap(
        [FromQuery] Guid? factoryId = null,
        CancellationToken ct = default)
    {
        if (_authOptions.Value.RequireAuthentication)
        {
            return Ok(new OpenBootstrapDto(true, [], [], [], []));
        }

        var rawFactories = await _db.Factories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(f => f.IsActive)
            .ToListAsync(ct);

        var factories = rawFactories
            .OrderBy(f => FactoryOrderKey(f.Code))
            .ThenBy(f => f.Code, StringComparer.OrdinalIgnoreCase)
            .ThenBy(f => f.CreatedAt)
            .Select(f => new OpenFactoryOptionDto(
                f.Id,
                f.Code,
                f.Name,
                f.CenterLatitude,
                f.CenterLongitude))
            .ToList();

        var hasFilterFactory = factoryId.HasValue && factories.Any(f => f.Id == factoryId.Value);
        var targetFactoryId = hasFilterFactory
            ? factoryId!.Value
            : (factories.Count > 0 ? factories[0].Id : Guid.Empty);

        var activeFactoryIds = hasFilterFactory
            ? new List<Guid> { targetFactoryId }
            : factories.Select(f => f.Id).ToList();

        var mheTypes = activeFactoryIds.Count == 0
            ? new List<OpenMheTypeOptionDto>()
            : await _db.MheTypes
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => activeFactoryIds.Contains(t.FactoryId) && t.IsActive)
                .OrderBy(t => t.Name)
                .Select(t => new OpenMheTypeOptionDto(
                    t.Id,
                    t.FactoryId,
                    t.Code,
                    t.Name,
                    t.IconKey))
                .ToListAsync(ct);

        var rawAssets = activeFactoryIds.Count == 0
            ? []
            : await _db.MheAssets
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(a => a.Factory)
                .Include(a => a.MheType)
                .Where(a => activeFactoryIds.Contains(a.FactoryId)
                    && a.MheType.IsActive
                    && a.OperationalStatus != MheOperationalStatus.Retired)
                .OrderBy(a => a.AssetNumber)
                .Select(a => new
                {
                    a.Id,
                    a.FactoryId,
                    FactoryCode = a.Factory.Code,
                    FactoryName = a.Factory.Name,
                    a.MheTypeId,
                    MheTypeCode = a.MheType.Code,
                    MheTypeName = a.MheType.Name,
                    a.AssetNumber,
                    a.CapacityKg,
                    a.AttributesJson,
                    a.OperationalStatus,
                    a.AvailabilityStatus,
                    a.CurrentBookingId
                })
                .ToListAsync(ct);

        var mheAssets = rawAssets
            .OrderBy(a => int.TryParse(a.AssetNumber, out var num) ? num : int.MaxValue)
            .ThenBy(a => a.AssetNumber, StringComparer.OrdinalIgnoreCase)
            .Select(a => new OpenMheAssetOptionDto(
                a.Id,
                a.FactoryId,
                a.MheTypeId,
                a.MheTypeCode,
                a.MheTypeName,
                a.AssetNumber,
                a.OperationalStatus.ToSnakeUpper(),
                a.AvailabilityStatus.ToSnakeUpper(),
                a.CurrentBookingId,
                a.FactoryCode,
                a.FactoryName,
                a.CapacityKg,
                ParseAttributes(a.AttributesJson)))
            .ToList();

        var drivers = new List<OpenDriverOptionDto>();
        if (targetFactoryId != Guid.Empty)
        {
            var rawDrivers = await _db.DriverAvailabilities
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.FactoryId == targetFactoryId && d.Driver.IsActive)
                .OrderBy(d => d.Driver.DriverCode)
                .Select(d => new
                {
                    d.DriverId,
                    d.Driver.DriverCode,
                    d.Driver.DisplayName,
                    d.FactoryId,
                    d.Status
                })
                .ToListAsync(ct);

            drivers = rawDrivers
                .Select(d => new OpenDriverOptionDto(
                    d.DriverId,
                    d.DriverCode,
                    d.DisplayName,
                    d.FactoryId,
                    d.Status.ToSnakeUpper()))
                .ToList();
        }

        return Ok(new OpenBootstrapDto(false, factories, drivers, mheTypes, mheAssets));
    }

    [HttpPost("driver-checkin")]
    public async Task<ActionResult<OpenDriverCheckInResponseDto>> DriverCheckIn(
        [FromBody] OpenDriverCheckInRequestDto request,
        CancellationToken ct = default)
    {
        if (_authOptions.Value.RequireAuthentication)
        {
            return NotFound();
        }

        Factory? factory = null;
        if (request.FactoryId.HasValue && request.FactoryId.Value != Guid.Empty)
        {
            factory = await _db.Factories
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(f => f.Id == request.FactoryId.Value && f.IsActive, ct)
                ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Selected factory was not found.", 404);
        }

        MheAsset? asset = null;
        if (request.MheAssetId.HasValue && request.MheAssetId.Value != Guid.Empty)
        {
            asset = await _db.MheAssets
                .IgnoreQueryFilters()
                .Include(a => a.Factory)
                .Include(a => a.MheType)
                .FirstOrDefaultAsync(a =>
                    a.Id == request.MheAssetId.Value
                    && (factory == null || a.FactoryId == factory.Id), ct);
        }
        else if (!string.IsNullOrWhiteSpace(request.MheNumber))
        {
            var num = request.MheNumber.Trim();
            asset = await _db.MheAssets
                .IgnoreQueryFilters()
                .Include(a => a.Factory)
                .Include(a => a.MheType)
                .FirstOrDefaultAsync(a =>
                    a.AssetNumber == num
                    && a.OperationalStatus != MheOperationalStatus.Retired
                    && (factory == null || a.FactoryId == factory.Id), ct);
        }

        if (asset is null)
        {
            throw new AppDomainException(
                factory is not null ? "MHE_NOT_IN_FACTORY" : "MHE_NOT_FOUND",
                factory is not null
                    ? "Selected MHE number does not belong to the chosen factory."
                    : "Selected MHE number was not found.",
                404);
        }

        factory ??= asset.Factory;
        if (!factory.IsActive)
        {
            throw new AppDomainException("FACTORY_NOT_ACTIVE", "The factory owning this MHE equipment is not active.", 404);
        }

        if (request.MheTypeId.HasValue && request.MheTypeId.Value != Guid.Empty && asset.MheTypeId != request.MheTypeId.Value)
        {
            throw new AppDomainException("MHE_TYPE_MISMATCH", $"MHE #{asset.AssetNumber} is a {asset.MheType.Name}, not the requested type.", 400);
        }

        if (asset.OperationalStatus != MheOperationalStatus.Operational)
        {
            throw new AppDomainException("MHE_NOT_OPERATIONAL", $"MHE #{asset.AssetNumber} is currently {asset.OperationalStatus.ToSnakeUpper()}.", 409);
        }

        var utcNow = DateTimeOffset.UtcNow;
        var driverCode = $"OP-{asset.AssetNumber}";

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.DriverCode == driverCode, ct);
        if (driver is null)
        {
            driver = new Driver
            {
                DriverCode = driverCode,
                DisplayName = $"Operator {asset.AssetNumber}",
                BadgeNumber = asset.AssetNumber,
                IsActive = true,
                CreatedAt = utcNow
            };
            _db.Drivers.Add(driver);
            await _db.SaveChangesAsync(ct);
        }

        var hasAssign = await _db.DriverFactoryAssignments
            .IgnoreQueryFilters()
            .AnyAsync(a => a.FactoryId == factory.Id && a.DriverId == driver.Id, ct);
        if (!hasAssign)
        {
            _db.DriverFactoryAssignments.Add(new DriverFactoryAssignment
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                IsPrimary = true,
                IsActive = true,
                AssignedAt = utcNow
            });
        }

        var hasQual = await _db.DriverQualifications
            .IgnoreQueryFilters()
            .AnyAsync(q => q.FactoryId == factory.Id && q.DriverId == driver.Id && q.MheTypeId == asset.MheTypeId && q.IsActive, ct);
        if (!hasQual)
        {
            _db.DriverQualifications.Add(new DriverQualification
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                MheTypeId = asset.MheTypeId,
                CertificationCode = $"CERT-{asset.AssetNumber}",
                ValidFrom = utcNow.AddDays(-1),
                IsActive = true
            });
        }

        // Release any other idle operator reference pointing to this same asset
        var priorHolders = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .Where(da => da.FactoryId == factory.Id
                && da.CurrentMheAssetId == asset.Id
                && da.DriverId != driver.Id
                && da.CurrentBookingId == null)
            .ToListAsync(ct);
        foreach (var holder in priorHolders)
        {
            holder.CurrentMheAssetId = null;
            holder.UpdatedAt = utcNow;
        }

        var avail = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(da => da.FactoryId == factory.Id && da.DriverId == driver.Id, ct);

        if (avail is null)
        {
            avail = new DriverAvailability
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                Status = DriverAvailabilityStatus.Available,
                IsOnline = true,
                CurrentMheAssetId = asset.Id,
                CurrentLatitude = request.Latitude.HasValue && request.Longitude.HasValue && GeoMath.IsValidCoordinate(request.Latitude.Value, request.Longitude.Value)
                    ? request.Latitude.Value
                    : factory.CenterLatitude,
                CurrentLongitude = request.Latitude.HasValue && request.Longitude.HasValue && GeoMath.IsValidCoordinate(request.Latitude.Value, request.Longitude.Value)
                    ? request.Longitude.Value
                    : factory.CenterLongitude,
                LastLocationAt = utcNow,
                LastHeartbeatAt = utcNow,
                UpdatedAt = utcNow
            };
            _db.DriverAvailabilities.Add(avail);
        }
        else
        {
            if (avail.CurrentBookingId.HasValue && asset.CurrentBookingId != avail.CurrentBookingId)
            {
                throw new AppDomainException("DRIVER_ON_ACTIVE_TRIP", "Complete the active trip before switching MHE equipment.", 409);
            }

            if (avail.CurrentBookingId is null)
            {
                if (asset.CurrentBookingId.HasValue)
                {
                    throw new AppDomainException("MHE_CURRENTLY_IN_USE", $"MHE #{asset.AssetNumber} is currently assigned to an active trip.", 409);
                }

                avail.Status = DriverAvailabilityStatus.Available;
            }

            avail.IsOnline = true;
            avail.CurrentMheAssetId = asset.Id;
            avail.LastHeartbeatAt = utcNow;
            if (request.Latitude.HasValue && request.Longitude.HasValue && GeoMath.IsValidCoordinate(request.Latitude.Value, request.Longitude.Value))
            {
                avail.CurrentLatitude = request.Latitude.Value;
                avail.CurrentLongitude = request.Longitude.Value;
                avail.LastLocationAt = utcNow;
            }
            else if (!avail.CurrentLatitude.HasValue
                || !avail.CurrentLongitude.HasValue
                || GeoMath.HaversineMeters(
                    factory.CenterLatitude,
                    factory.CenterLongitude,
                    avail.CurrentLatitude.Value,
                    avail.CurrentLongitude.Value) > Math.Max(factory.GeofenceRadiusMeters, 2000))
            {
                avail.CurrentLatitude = factory.CenterLatitude;
                avail.CurrentLongitude = factory.CenterLongitude;
                avail.LastLocationAt = utcNow;
            }
            else
            {
                avail.LastLocationAt = utcNow;
            }
            avail.UpdatedAt = utcNow;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var searchingBookingIds = await _db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.FactoryId == factory.Id && b.Status == BookingStatus.SearchingForDriver)
            .Select(b => b.Id)
            .ToListAsync(ct);

        foreach (var bId in searchingBookingIds)
        {
            await _wakeup.NotifyBookingQueuedAsync(bId, ct);
        }

        return Ok(new OpenDriverCheckInResponseDto(
            factory.Id,
            factory.Code,
            factory.Name,
            driver.Id,
            driver.DriverCode,
            driver.DisplayName,
            asset.Id,
            asset.AssetNumber,
            asset.MheTypeId,
            asset.MheType.Code,
            asset.MheType.Name,
            asset.CapacityKg,
            ParseAttributes(asset.AttributesJson)));
    }

    private static readonly JsonSerializerOptions AttrJsonOptions = new(JsonSerializerDefaults.Web);

    private static OpenMheAttributesDto? ParseAttributes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<OpenMheAttributesDto>(json, AttrJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static int FactoryOrderKey(string code) => code.ToUpperInvariant() switch
    {
        "PT" => 1,
        "RI" => 2,
        "CI" => 3,
        "SFO" => 4,
        "OTHERS" => 5,
        _ => 10
    };
}

public sealed record OpenBootstrapDto(
    bool AuthRequired,
    IReadOnlyList<OpenFactoryOptionDto> Factories,
    IReadOnlyList<OpenDriverOptionDto> Drivers,
    IReadOnlyList<OpenMheTypeOptionDto> MheTypes,
    IReadOnlyList<OpenMheAssetOptionDto> MheAssets);

public sealed record OpenFactoryOptionDto(
    Guid Id,
    string Code,
    string Name,
    double CenterLatitude,
    double CenterLongitude);

public sealed record OpenDriverOptionDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    Guid FactoryId,
    string AvailabilityStatus);

public sealed record OpenMheTypeOptionDto(
    Guid Id,
    Guid FactoryId,
    string Code,
    string Name,
    string IconKey);

public sealed record OpenMheAttributesDto(
    string? AssignedTo,
    string? Supervisor,
    string? Bay,
    string? DeviceImei,
    string? YearMf,
    string? MovingType,
    string? Make,
    string? MachineModel,
    string? CapacityName,
    string? Vsm,
    string? Nomenclature,
    string? InTime,
    string? OutTime,
    string? LastUpdatedTime);

public sealed record OpenMheAssetOptionDto(
    Guid Id,
    Guid FactoryId,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    string AssetNumber,
    string OperationalStatus,
    string AvailabilityStatus,
    Guid? CurrentBookingId,
    string FactoryCode = "",
    string FactoryName = "",
    decimal CapacityKg = 0m,
    OpenMheAttributesDto? Attributes = null);

public sealed record OpenDriverCheckInRequestDto(
    Guid? FactoryId = null,
    Guid? MheAssetId = null,
    string? MheNumber = null,
    Guid? MheTypeId = null,
    double? Latitude = null,
    double? Longitude = null);

public sealed record OpenDriverCheckInResponseDto(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    Guid MheAssetId,
    string MheNumber,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal CapacityKg = 0m,
    OpenMheAttributesDto? Attributes = null);
