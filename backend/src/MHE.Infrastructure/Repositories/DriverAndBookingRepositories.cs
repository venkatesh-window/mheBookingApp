using Microsoft.EntityFrameworkCore;
using MHE.Application.DTOs;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Drivers;
using MHE.Application.Modules.Routing;
using MHE.Application.Modules.Tracking;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class DriverRepository : IDriverRepository
{
    private readonly MheDbContext _db;

    public DriverRepository(MheDbContext db) => _db = db;

    public Task<Driver?> GetDriverAsync(Guid driverId, CancellationToken ct = default) =>
        _db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId && d.IsActive, ct);

    public Task<DriverAvailability?> GetDriverAvailabilityAsync(Guid factoryId, Guid driverId, CancellationToken ct = default) =>
        _db.DriverAvailabilities
            .Include(a => a.Driver)
            .Include(a => a.Factory)
            .Include(a => a.CurrentMheAsset)
                .ThenInclude(m => m!.MheType)
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);

    public async Task<IReadOnlyList<string>> GetActiveQualifiedMheTypeCodesAsync(
        Guid factoryId,
        Guid driverId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        return await _db.DriverQualifications
            .AsNoTracking()
            .Include(q => q.MheType)
            .Where(q => q.FactoryId == factoryId
                && q.DriverId == driverId
                && q.IsActive
                && q.ValidFrom <= utcNow
                && (q.ValidUntil == null || q.ValidUntil >= utcNow))
            .Select(q => q.MheType.Code)
            .Distinct()
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<IncomingBookingRequestDto>> GetPendingOffersForDriverAsync(
        Guid factoryId,
        Guid driverId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var pending = await _db.BookingDriverNotifications
            .AsNoTracking()
            .Include(n => n.Booking)
                .ThenInclude(b => b.MheType)
            .Include(n => n.Booking)
                .ThenInclude(b => b.Locations)
            .Where(n => n.FactoryId == factoryId
                && n.DriverId == driverId
                && n.ResponseStatus == DriverNotificationResponseStatus.Pending
                && n.Booking.Status == BookingStatus.SearchingForDriver
                && n.DispatchAttemptNumber == n.Booking.DispatchAttemptNumber
                && (n.ExpiresAt == null || n.ExpiresAt > utcNow))
            .OrderByDescending(n => n.NotifiedAt)
            .ToListAsync(ct);

        return pending.Select(n =>
        {
            var pickup = n.Booking.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
            var drop = n.Booking.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);
            return new IncomingBookingRequestDto(
                n.BookingId,
                n.Booking.BookingReference,
                n.FactoryId,
                n.Booking.MheTypeId,
                n.Booking.MheType.Code,
                n.Booking.MheType.Name,
                n.Booking.RequiredCapacityKg,
                pickup is null
                    ? new BookingLocationDto("PICKUP", null, string.Empty, 0, 0)
                    : new BookingLocationDto("PICKUP", pickup.FactoryLocationId, pickup.Label, pickup.Latitude, pickup.Longitude),
                drop is null
                    ? new BookingLocationDto("DROP", null, string.Empty, 0, 0)
                    : new BookingLocationDto("DROP", drop.FactoryLocationId, drop.Label, drop.Latitude, drop.Longitude),
                Math.Round(n.DistanceMeters, 1),
                n.NotifiedAtRadiusMeters,
                n.NotifiedAt,
                n.Booking.NextRadiusExpansionAt);
        }).ToList();
    }

    public async Task<IReadOnlyList<DriverBookingSummaryDto>> GetRecentAssignmentsAsync(
        Guid factoryId,
        Guid driverId,
        int take,
        CancellationToken ct = default)
    {
        var items = await _db.Bookings
            .AsNoTracking()
            .Include(b => b.MheType)
            .Include(b => b.AllocatedMheAsset)
            .Include(b => b.Locations)
            .Where(b => b.FactoryId == factoryId && b.AssignedDriverId == driverId)
            .OrderByDescending(b => b.CreatedAt)
            .Take(take)
            .ToListAsync(ct);

        return items.Select(b =>
        {
            var pickup = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
            var drop = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);
            return new DriverBookingSummaryDto(
                b.Id,
                b.BookingReference,
                b.Status.ToSnakeUpper(),
                b.MheType.Name,
                b.AllocatedMheAsset?.AssetNumber,
                pickup is null
                    ? new BookingLocationDto("PICKUP", null, string.Empty, 0, 0)
                    : new BookingLocationDto("PICKUP", pickup.FactoryLocationId, pickup.Label, pickup.Latitude, pickup.Longitude),
                drop is null
                    ? new BookingLocationDto("DROP", null, string.Empty, 0, 0)
                    : new BookingLocationDto("DROP", drop.FactoryLocationId, drop.Label, drop.Latitude, drop.Longitude),
                b.CreatedAt,
                b.AcceptedAt,
                b.CompletedAt);
        }).ToList();
    }

    public Task<Booking?> GetActiveBookingForDriverAsync(Guid factoryId, Guid driverId, CancellationToken ct = default) =>
        _db.Bookings
            .AsNoTracking()
            .Include(b => b.MheType)
            .Include(b => b.AllocatedMheAsset)
            .Include(b => b.AssignedDriver)
            .Include(b => b.Locations)
            .Include(b => b.Routes)
            .Include(b => b.StatusHistory)
            .Include(b => b.DriverNotifications)
            .FirstOrDefaultAsync(b => b.FactoryId == factoryId
                && b.AssignedDriverId == driverId
                && (b.Status == BookingStatus.Accepted
                    || b.Status == BookingStatus.EnRouteToPickup
                    || b.Status == BookingStatus.ArrivedAtPickup
                    || b.Status == BookingStatus.OtpPending
                    || b.Status == BookingStatus.PickupVerified
                    || b.Status == BookingStatus.EnRouteToDestination
                    || b.Status == BookingStatus.ArrivedAtDestination), ct);

    public async Task UpdateAvailabilityAsync(DriverAvailability availability, CancellationToken ct = default)
    {
        _db.DriverAvailabilities.Update(availability);
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class BookingRepository : IBookingRepository
{
    private readonly MheDbContext _db;

    public BookingRepository(MheDbContext db) => _db = db;

    public Task<Booking?> GetBookingByIdAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default) =>
        _db.Bookings
            .Include(b => b.MheType)
            .Include(b => b.AllocatedMheAsset)
            .Include(b => b.AssignedDriver)
            .Include(b => b.Locations)
            .Include(b => b.Routes)
            .Include(b => b.StatusHistory)
            .Include(b => b.DriverNotifications)
            .Include(b => b.DeliveryOtps)
            .FirstOrDefaultAsync(b => b.FactoryId == factoryId && b.Id == bookingId, ct);

    public async Task<IReadOnlyList<Booking>> ListFactoryBookingsAsync(
        Guid factoryId,
        BookingStatus? status,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = _db.Bookings
            .AsNoTracking()
            .Include(b => b.MheType)
            .Include(b => b.AllocatedMheAsset)
            .Include(b => b.AssignedDriver)
            .Include(b => b.Locations)
            .Include(b => b.Routes)
            .Include(b => b.StatusHistory)
            .Include(b => b.DriverNotifications)
            .Where(b => b.FactoryId == factoryId);

        if (status.HasValue)
            query = query.Where(b => b.Status == status.Value);

        return await query
            .OrderByDescending(b => b.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
    }

    public async Task<int> CountOverlappingBookingsForTypeAsync(
        Guid factoryId,
        Guid mheTypeId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken ct = default)
    {
        var active = await _db.Bookings
            .AsNoTracking()
            .Where(b => b.FactoryId == factoryId
                && b.MheTypeId == mheTypeId
                && b.Status != BookingStatus.Completed
                && b.Status != BookingStatus.Cancelled
                && b.Status != BookingStatus.Expired
                && b.Status != BookingStatus.Failed
                && b.Status != BookingStatus.DriverNotFound)
            .Select(b => new
            {
                Start = b.ScheduledStartAt ?? b.CreatedAt,
                b.EstimatedDurationMinutes
            })
            .ToListAsync(ct);

        return active.Count(x =>
        {
            var existingEnd = x.Start.AddMinutes(x.EstimatedDurationMinutes);
            return x.Start < windowEnd && existingEnd > windowStart;
        });
    }

    public async Task<(int OperationalAssets, int QualifiedDrivers)> GetCapacityCountsForTypeAsync(
        Guid factoryId,
        Guid mheTypeId,
        DateTimeOffset targetTime,
        CancellationToken ct = default)
    {
        var assets = await _db.MheAssets
            .AsNoTracking()
            .CountAsync(a => a.FactoryId == factoryId
                && a.MheTypeId == mheTypeId
                && a.OperationalStatus == MheOperationalStatus.Operational, ct);

        var drivers = await _db.DriverQualifications
            .AsNoTracking()
            .Join(_db.DriverFactoryAssignments.AsNoTracking(),
                q => new { q.DriverId, q.FactoryId },
                a => new { a.DriverId, a.FactoryId },
                (q, a) => new { q, a })
            .CountAsync(x => x.q.FactoryId == factoryId
                && x.q.MheTypeId == mheTypeId
                && x.q.IsActive
                && x.q.ValidFrom <= targetTime
                && (x.q.ValidUntil == null || x.q.ValidUntil >= targetTime)
                && x.a.IsActive, ct);

        return (assets, drivers);
    }

    public Task AddBookingAsync(Booking booking, CancellationToken ct = default)
    {
        _db.Bookings.Add(booking);
        return Task.CompletedTask;
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);

    public async Task<bool> CancelBookingAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        ActorType actorType,
        string actorId,
        string reason,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (booking is null || !Domain.StateMachine.BookingStateMachine.PrePickupCancellableStatuses.Contains(booking.Status))
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        var prev = booking.Status;
        booking.Status = BookingStatus.Cancelled;
        booking.NextRadiusExpansionAt = null;
        booking.UpdatedAt = utcNow;

        if (booking.AssignedDriverId.HasValue)
        {
            var da = await _db.DriverAvailabilities
                .FirstOrDefaultAsync(d => d.FactoryId == factoryId && d.DriverId == booking.AssignedDriverId.Value, ct);
            if (da is not null && da.CurrentBookingId == bookingId)
            {
                da.CurrentBookingId = null;
                da.Status = da.IsOnline ? DriverAvailabilityStatus.Available : DriverAvailabilityStatus.Offline;
                da.UpdatedAt = utcNow;
            }
        }

        if (booking.AllocatedMheAssetId.HasValue)
        {
            var asset = await _db.MheAssets
                .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.Id == booking.AllocatedMheAssetId.Value, ct);
            if (asset is not null && asset.CurrentBookingId == bookingId)
            {
                asset.CurrentBookingId = null;
                asset.AvailabilityStatus = asset.OperationalStatus == MheOperationalStatus.Operational
                    ? MheAvailabilityStatus.Available
                    : MheAvailabilityStatus.Unavailable;
                asset.UpdatedAt = utcNow;
            }
        }

        var activeAssignment = await _db.BookingAssignments
            .FirstOrDefaultAsync(a => a.BookingId == bookingId && a.AssignmentStatus == AssignmentStatus.Active, ct);
        if (activeAssignment is not null)
        {
            activeAssignment.AssignmentStatus = AssignmentStatus.Cancelled;
            activeAssignment.ReleasedAt = utcNow;
        }

        var pendingOffers = await _db.BookingDriverNotifications
            .Where(n => n.BookingId == bookingId && n.ResponseStatus == DriverNotificationResponseStatus.Pending)
            .ToListAsync(ct);
        foreach (var o in pendingOffers)
        {
            o.ResponseStatus = DriverNotificationResponseStatus.Expired;
            o.RespondedAt = utcNow;
        }

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.Cancelled,
            ActorType = actorType,
            ActorId = actorId,
            Reason = reason,
            OccurredAt = utcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public async Task<bool> RetryBookingAsync(
        Guid factoryId,
        Guid bookingId,
        int initialRadiusMeters,
        int expansionIntervalSeconds,
        string actorId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .FirstOrDefaultAsync(ct);

        if (booking is null || booking.Status is not (BookingStatus.DriverNotFound or BookingStatus.Expired))
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        var prev = booking.Status;
        booking.Status = BookingStatus.SearchingForDriver;
        booking.DispatchAttemptNumber += 1;
        booking.CurrentSearchRadiusMeters = initialRadiusMeters;
        booking.DispatchStartedAt = utcNow;
        booking.NextRadiusExpansionAt = utcNow.AddSeconds(expansionIntervalSeconds);
        booking.UpdatedAt = utcNow;

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.SearchingForDriver,
            ActorType = ActorType.UserPortal,
            ActorId = actorId,
            Reason = $"Dispatch retry attempt #{booking.DispatchAttemptNumber} started at {initialRadiusMeters}m",
            OccurredAt = utcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    public Task AddDelayReportAsync(DelayReport report, CancellationToken ct = default)
    {
        _db.DelayReports.Add(report);
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<SearchingAvailableVehicleDto>> GetAvailableVehiclesNearBookingAsync(
        Guid factoryId,
        Guid bookingId,
        CancellationToken ct = default)
    {
        var booking = await _db.Bookings
            .AsNoTracking()
            .Include(b => b.MheType)
            .Include(b => b.Locations)
            .FirstOrDefaultAsync(b => b.FactoryId == factoryId && b.Id == bookingId, ct);

        if (booking is null) return [];

        var pickup = booking.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
        if (pickup is null) return [];

        var now = DateTimeOffset.UtcNow;
        var reqCap = booking.RequiredCapacityKg;

        var qualifiedDriverIds = (await _db.DriverQualifications
            .AsNoTracking()
            .Where(q => q.FactoryId == factoryId
                && q.MheTypeId == booking.MheTypeId
                && q.IsActive
                && q.ValidFrom <= now
                && (q.ValidUntil == null || q.ValidUntil >= now))
            .Select(q => q.DriverId)
            .Distinct()
            .ToListAsync(ct))
            .ToHashSet();

        if (qualifiedDriverIds.Count == 0) return [];

        var availabilities = await _db.DriverAvailabilities
            .AsNoTracking()
            .Include(a => a.Driver)
            .Include(a => a.CurrentMheAsset)
                .ThenInclude(m => m!.MheType)
            .Where(a => a.FactoryId == factoryId
                && a.IsOnline
                && a.Status == DriverAvailabilityStatus.Available
                && a.CurrentBookingId == null
                && a.CurrentLatitude != null
                && a.CurrentLongitude != null
                && a.Driver.IsActive
                && a.CurrentMheAsset != null
                && a.CurrentMheAsset.MheTypeId == booking.MheTypeId
                && a.CurrentMheAsset.OperationalStatus == MheOperationalStatus.Operational
                && a.CurrentMheAsset.CurrentBookingId == null)
            .ToListAsync(ct);

        return availabilities
            .Where(a => qualifiedDriverIds.Contains(a.DriverId)
                && a.CurrentMheAsset is not null
                && (!reqCap.HasValue || a.CurrentMheAsset.CapacityKg >= reqCap.Value))
            .Select(a =>
            {
                var lat = a.CurrentLatitude!.Value;
                var lon = a.CurrentLongitude!.Value;
                var dist = GeoMath.HaversineMeters(pickup.Latitude, pickup.Longitude, lat, lon);
                return new SearchingAvailableVehicleDto(
                    a.CurrentMheAsset!.AssetNumber,
                    a.CurrentMheAsset.MheType.Name,
                    lat,
                    lon,
                    Math.Round(dist, 1));
            })
            .OrderBy(v => v.DistanceFromPickupMeters)
            .ToList();
    }

    public async Task<IReadOnlyList<Guid>> GetSearchingBookingIdsAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.Bookings
            .AsNoTracking()
            .Where(b => b.FactoryId == factoryId && b.Status == BookingStatus.SearchingForDriver)
            .Select(b => b.Id)
            .ToListAsync(ct);
}

public sealed class TrackingRepository : ITrackingRepository
{
    private readonly MheDbContext _db;

    public TrackingRepository(MheDbContext db) => _db = db;

    public Task<bool> ClientPointExistsAsync(Guid clientPointId, CancellationToken ct = default) =>
        _db.DriverLocations.IgnoreQueryFilters().AsNoTracking().AnyAsync(l => l.ClientPointId == clientPointId, ct);

    public async Task<TrackingSession?> GetOrCreateSessionAsync(
        Guid factoryId,
        Guid bookingId,
        Guid driverId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var session = await _db.TrackingSessions
            .FirstOrDefaultAsync(s => s.FactoryId == factoryId && s.BookingId == bookingId && s.SessionStatus == TrackingSessionStatus.Active, ct);

        if (session is not null) return session;

        session = new TrackingSession
        {
            FactoryId = factoryId,
            BookingId = bookingId,
            DriverId = driverId,
            SessionStatus = TrackingSessionStatus.Active,
            StartedAt = utcNow,
            LastPingAt = utcNow,
            IsStale = false
        };
        _db.TrackingSessions.Add(session);
        await _db.SaveChangesAsync(ct);
        return session;
    }

    public Task<TrackingSession?> GetActiveSessionAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default) =>
        _db.TrackingSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.FactoryId == factoryId && s.BookingId == bookingId && s.SessionStatus == TrackingSessionStatus.Active, ct);

    public async Task UpdateSessionDeviationStateAsync(
        Guid sessionId,
        int consecutiveDeviationCount,
        DateTimeOffset? lastDeviationEventAt,
        DateTimeOffset? lastDeviationConfirmedAt,
        CancellationToken ct = default)
    {
        var session = await _db.TrackingSessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null) return;

        session.ConsecutiveDeviationCount = consecutiveDeviationCount;
        session.LastDeviationEventAt = lastDeviationEventAt;
        session.LastDeviationConfirmedAt = lastDeviationConfirmedAt;
        await _db.SaveChangesAsync(ct);
    }

    public Task<DriverAvailability?> GetDriverAvailabilityAsync(Guid factoryId, Guid driverId, CancellationToken ct = default) =>
        _db.DriverAvailabilities
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);

    public Task<DriverLocation?> GetLatestBookingLocationAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default) =>
        _db.DriverLocations
            .AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.BookingId == bookingId)
            .OrderByDescending(l => l.ClientTimestampUtc)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<DriverLocation>> GetBookingLocationHistoryAsync(
        Guid factoryId,
        Guid bookingId,
        int take,
        CancellationToken ct = default)
    {
        var recentDesc = await _db.DriverLocations
            .AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.BookingId == bookingId)
            .OrderByDescending(l => l.ClientTimestampUtc)
            .Take(take)
            .ToListAsync(ct);

        recentDesc.Reverse();
        return recentDesc;
    }

    public async Task InsertLocationAndUpdateDriverAsync(
        DriverLocation location,
        bool updateDriverCurrentPosition,
        CancellationToken ct = default)
    {
        _db.DriverLocations.Add(location);

        if (updateDriverCurrentPosition)
        {
            var da = await _db.DriverAvailabilities
                .FirstOrDefaultAsync(a => a.FactoryId == location.FactoryId && a.DriverId == location.DriverId, ct);

            if (da is not null && (da.LastLocationAt is null || location.ClientTimestampUtc >= da.LastLocationAt.Value))
            {
                da.CurrentLatitude = location.MatchedLatitude ?? location.FilteredLatitude ?? location.RawLatitude;
                da.CurrentLongitude = location.MatchedLongitude ?? location.FilteredLongitude ?? location.RawLongitude;
                da.LastLocationAt = location.ClientTimestampUtc;
                da.LastHeartbeatAt = location.ReceivedAtUtc;
                da.IsOnline = true;
                da.UpdatedAt = location.ReceivedAtUtc;
            }

            if (location.TrackingSessionId.HasValue)
            {
                var session = await _db.TrackingSessions.FirstOrDefaultAsync(s => s.Id == location.TrackingSessionId.Value, ct);
                if (session is not null)
                {
                    session.LastPingAt = location.ClientTimestampUtc;
                    session.IsStale = false;
                }
            }
        }

        await _db.SaveChangesAsync(ct);
    }

    public async Task AddRouteDeviationEventAsync(RouteDeviationEvent deviationEvent, CancellationToken ct = default)
    {
        _db.RouteDeviationEvents.Add(deviationEvent);
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class RouteRepository : IRouteRepository
{
    private readonly MheDbContext _db;

    public RouteRepository(MheDbContext db) => _db = db;

    public async Task<Route?> GetActiveRouteForBookingAsync(
        Guid factoryId,
        Guid bookingId,
        RouteLegType? legType = null,
        CancellationToken ct = default)
    {
        var query = _db.Routes
            .AsNoTracking()
            .Where(r => r.FactoryId == factoryId && r.BookingId == bookingId && r.IsActive);

        if (legType.HasValue)
            query = query.Where(r => r.LegType == legType.Value);

        return await query
            .OrderByDescending(r => r.CalculatedAt)
            .ThenByDescending(r => r.RouteVersion)
            .FirstOrDefaultAsync(ct);
    }

    public Task<Route?> GetRouteByIdAsync(Guid factoryId, Guid routeId, CancellationToken ct = default) =>
        _db.Routes.AsNoTracking().FirstOrDefaultAsync(r => r.FactoryId == factoryId && r.Id == routeId, ct);

    public async Task<Route> SaveNewActiveRouteAsync(
        Route routeEntity,
        bool supersedeExistingOfLeg,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var existingForBooking = await _db.Routes
            .Where(r => r.FactoryId == routeEntity.FactoryId && r.BookingId == routeEntity.BookingId)
            .ToListAsync(ct);

        var sameLeg = existingForBooking.Where(r => r.LegType == routeEntity.LegType).ToList();
        var nextVersion = sameLeg.Count == 0
            ? 1
            : sameLeg.Max(r => r.RouteVersion) + 1;

        if (supersedeExistingOfLeg)
        {
            foreach (var old in existingForBooking.Where(r => r.IsActive))
            {
                old.IsActive = false;
                old.RouteStatus = old.LegType == routeEntity.LegType ? "SUPERSEDED" : "COMPLETED";
            }
        }

        routeEntity.RouteVersion = nextVersion;
        routeEntity.IsActive = true;
        _db.Routes.Add(routeEntity);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return routeEntity;
    }
}
