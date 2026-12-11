using System.Text.Json;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Bookings;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Drivers;

public interface IDriverRepository
{
    Task<Driver?> GetDriverAsync(Guid driverId, CancellationToken ct = default);
    Task<DriverAvailability?> GetDriverAvailabilityAsync(Guid factoryId, Guid driverId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetActiveQualifiedMheTypeCodesAsync(Guid factoryId, Guid driverId, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<IReadOnlyList<IncomingBookingRequestDto>> GetPendingOffersForDriverAsync(Guid factoryId, Guid driverId, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<IReadOnlyList<DriverBookingSummaryDto>> GetRecentAssignmentsAsync(Guid factoryId, Guid driverId, int take, CancellationToken ct = default);
    Task<Booking?> GetActiveBookingForDriverAsync(Guid factoryId, Guid driverId, CancellationToken ct = default);
    Task UpdateAvailabilityAsync(DriverAvailability availability, CancellationToken ct = default);
}

public sealed class DriverOperationsService
{
    private readonly IDriverRepository _drivers;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly IBookingRepository? _bookings;
    private readonly IDispatchWakeupSignal? _wakeup;

    public DriverOperationsService(
        IDriverRepository drivers,
        ICurrentFactoryContext context,
        IClock clock,
        IAuditLogger audit,
        IBookingRepository? bookings = null,
        IDispatchWakeupSignal? wakeup = null)
    {
        _drivers = drivers;
        _context = context;
        _clock = clock;
        _audit = audit;
        _bookings = bookings;
        _wakeup = wakeup;
    }

    public async Task<DriverProfileDto> GetProfileAsync(CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var availability = await _drivers.GetDriverAvailabilityAsync(factoryId, driverId, ct)
            ?? throw new AppDomainException("DRIVER_NOT_ASSIGNED_TO_FACTORY", "Driver is not assigned to the authorized factory.", 403);

        var qualifications = await _drivers.GetActiveQualifiedMheTypeCodesAsync(factoryId, driverId, now, ct);
        var recent = await _drivers.GetRecentAssignmentsAsync(factoryId, driverId, 15, ct);
        var active = await _drivers.GetActiveBookingForDriverAsync(factoryId, driverId, ct);

        DriverCheckedOutMheDto? mheDto = null;
        if (availability.CurrentMheAsset is not null)
        {
            var asset = availability.CurrentMheAsset;
            mheDto = new DriverCheckedOutMheDto(
                asset.Id,
                asset.AssetNumber,
                asset.MheTypeId,
                asset.MheType.Code,
                asset.MheType.Name,
                asset.CapacityKg,
                asset.OperationalStatus.ToSnakeUpper(),
                asset.AvailabilityStatus.ToSnakeUpper(),
                ParseAssetAttributes(asset.AttributesJson));
        }

        BookingResponseDto? activeDto = active is null ? null : Bookings.BookingMapper.ToDriverSafeDto(active);

        return new DriverProfileDto(
            driverId,
            availability.Driver.DriverCode,
            availability.Driver.DisplayName,
            availability.Driver.BadgeNumber,
            factoryId,
            availability.Factory.Name,
            availability.Status.ToSnakeUpper(),
            availability.IsOnline,
            availability.CurrentLatitude,
            availability.CurrentLongitude,
            availability.LastLocationAt,
            availability.LastHeartbeatAt,
            qualifications,
            mheDto,
            activeDto,
            recent);
    }

    public async Task<DriverProfileDto> UpdateAvailabilityAsync(
        UpdateDriverAvailabilityRequestDto request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);

        if (!Enum.TryParse<DriverAvailabilityStatus>(request.Status, ignoreCase: true, out var targetStatus))
            throw new AppDomainException("INVALID_AVAILABILITY_STATUS", $"Unsupported driver availability status '{request.Status}'.", 400);

        if (targetStatus == DriverAvailabilityStatus.OnTrip)
            throw new AppDomainException("INVALID_AVAILABILITY_STATUS", "Drivers cannot manually set ON_TRIP; status is managed by booking assignment.", 409);

        var availability = await _drivers.GetDriverAvailabilityAsync(factoryId, driverId, ct)
            ?? throw new AppDomainException("DRIVER_NOT_ASSIGNED_TO_FACTORY", "Driver is not assigned to the authorized factory.", 403);

        if (availability.CurrentBookingId is not null)
            throw new AppDomainException("DRIVER_HAS_ACTIVE_TRIP", "Cannot change availability status while assigned to an active booking.", 409);

        var now = _clock.UtcNow;
        if (request.Latitude.HasValue && request.Longitude.HasValue)
        {
            if (!GeoMath.IsValidCoordinate(request.Latitude.Value, request.Longitude.Value))
                throw new AppDomainException("INVALID_COORDINATES", "Latitude or longitude is out of bounds.", 400);

            availability.CurrentLatitude = request.Latitude.Value;
            availability.CurrentLongitude = request.Longitude.Value;
            availability.LastLocationAt = now;
        }

        availability.Status = targetStatus;
        availability.IsOnline = targetStatus != DriverAvailabilityStatus.Offline;
        availability.LastHeartbeatAt = now;
        availability.UpdatedAt = now;

        await _drivers.UpdateAvailabilityAsync(availability, ct);

        await _audit.LogAsync(
            factoryId,
            ActorType.DriverPortal,
            driverId.ToString(),
            "DRIVER_AVAILABILITY_UPDATED",
            "DriverAvailability",
            availability.Id.ToString(),
            metadata: new { targetStatus = targetStatus.ToString(), availability.IsOnline },
            ct: ct);

        if (targetStatus == DriverAvailabilityStatus.Available && _bookings is not null && _wakeup is not null)
        {
            var searchingIds = await _bookings.GetSearchingBookingIdsAsync(factoryId, ct);
            foreach (var bId in searchingIds)
            {
                await _wakeup.NotifyBookingQueuedAsync(bId, ct);
            }
        }

        return await GetProfileAsync(ct);
    }

    public async Task<IReadOnlyList<IncomingBookingRequestDto>> GetPendingRequestsAsync(CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        return await _drivers.GetPendingOffersForDriverAsync(factoryId, driverId, _clock.UtcNow, ct);
    }

    private static readonly JsonSerializerOptions AttrJsonOpts = new(JsonSerializerDefaults.Web);

    private static EquipmentAttributesDto? ParseAssetAttributes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<EquipmentAttributesDto>(json, AttrJsonOpts);
        }
        catch
        {
            return null;
        }
    }

    private void EnsureDriverContext(out Guid factoryId, out Guid driverId)
    {
        if (!_context.HasFactoryScope || _context.ContextType != ContextType.DriverPortal || _context.DriverId is null)
            throw new AppDomainException("DRIVER_CONTEXT_REQUIRED", "An authorized driver device context is required.", 403);

        factoryId = _context.FactoryId;
        driverId = _context.DriverId.Value;
    }
}
