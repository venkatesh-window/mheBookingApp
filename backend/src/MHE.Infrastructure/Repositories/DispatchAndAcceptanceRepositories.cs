using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using MHE.Application.DTOs;
using MHE.Application.Modules.Assignment;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Dispatch;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.Infrastructure.Repositories;

public sealed class DispatchRepository : IDispatchRepository
{
    private readonly MheDbContext _db;
    private readonly IPostGisCapabilityProbe _postGisProbe;
    private readonly IOptions<ContextAuthOptions> _authOptions;
    private readonly IOptions<DispatchOptions> _dispatchOptions;

    public DispatchRepository(
        MheDbContext db,
        IPostGisCapabilityProbe postGisProbe,
        IOptions<ContextAuthOptions>? authOptions = null,
        IOptions<DispatchOptions>? dispatchOptions = null)
    {
        _db = db;
        _postGisProbe = postGisProbe;
        _authOptions = authOptions ?? Options.Create(new ContextAuthOptions());
        _dispatchOptions = dispatchOptions ?? Options.Create(new DispatchOptions());
    }

    public async Task<int> ReleaseDueScheduledBookingsAsync(DateTimeOffset utcNow, CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var dueIds = await _db.Bookings
            .FromSqlInterpolated($@"
                SELECT * FROM bookings
                WHERE status = 'CREATED'
                  AND is_scheduled = true
                  AND scheduled_release_at IS NOT NULL
                  AND scheduled_release_at <= {utcNow}
                ORDER BY scheduled_release_at
                FOR UPDATE SKIP LOCKED
                LIMIT 50")
            .IgnoreQueryFilters()
            .Select(b => b.Id)
            .ToListAsync(ct);

        if (dueIds.Count == 0)
        {
            await tx.CommitAsync(ct);
            return 0;
        }

        var bookings = await _db.Bookings
            .IgnoreQueryFilters()
            .Include(b => b.Factory)
                .ThenInclude(f => f.DispatchConfig)
            .Where(b => dueIds.Contains(b.Id))
            .ToListAsync(ct);

        var released = 0;
        foreach (var b in bookings)
        {
            var cfg = b.Factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = b.FactoryId };
            var expiryCutoff = (b.ScheduledStartAt ?? utcNow).AddMinutes(cfg.ScheduledBookingGraceMinutes);
            if (utcNow > expiryCutoff)
            {
                b.Status = BookingStatus.Expired;
                b.UpdatedAt = utcNow;
                _db.BookingStatusHistories.Add(new BookingStatusHistory
                {
                    BookingId = b.Id,
                    FactoryId = b.FactoryId,
                    PreviousStatus = BookingStatus.Created,
                    NewStatus = BookingStatus.Expired,
                    ActorType = ActorType.SystemWorker,
                    ActorId = "SCHEDULED_RELEASE_WORKER",
                    Reason = "Scheduled booking window missed before dispatch.",
                    OccurredAt = utcNow
                });
                continue;
            }

            b.Status = BookingStatus.SearchingForDriver;
            b.CurrentSearchRadiusMeters = cfg.InitialRadiusMeters;
            b.DispatchStartedAt = utcNow;
            b.NextRadiusExpansionAt = utcNow.AddSeconds(cfg.ExpansionIntervalSeconds);
            b.UpdatedAt = utcNow;

            _db.BookingStatusHistories.Add(new BookingStatusHistory
            {
                BookingId = b.Id,
                FactoryId = b.FactoryId,
                PreviousStatus = BookingStatus.Created,
                NewStatus = BookingStatus.SearchingForDriver,
                ActorType = ActorType.SystemWorker,
                ActorId = "SCHEDULED_RELEASE_WORKER",
                Reason = $"Scheduled booking released at {cfg.InitialRadiusMeters}m",
                OccurredAt = utcNow
            });
            released++;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return released;
    }

    public async Task<IReadOnlyList<DueDispatchBooking>> ClaimBookingsDueForSweepOrExpansionAsync(
        Guid? specificBookingId,
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        List<Booking> due;
        if (specificBookingId.HasValue)
        {
            due = await _db.Bookings
                .FromSqlInterpolated($@"
                    SELECT * FROM bookings
                    WHERE id = {specificBookingId.Value}
                      AND status = 'SEARCHING_FOR_DRIVER'
                    FOR UPDATE SKIP LOCKED")
                .IgnoreQueryFilters()
                .Include(b => b.MheType)
                .Include(b => b.Locations)
                .Include(b => b.Factory)
                    .ThenInclude(f => f.DispatchConfig)
                .ToListAsync(ct);
        }
        else
        {
            var claimedIds = await _db.Bookings
                .FromSqlInterpolated($@"
                    SELECT * FROM bookings
                    WHERE status = 'SEARCHING_FOR_DRIVER'
                      AND next_radius_expansion_at IS NOT NULL
                      AND next_radius_expansion_at <= {utcNow}
                    ORDER BY next_radius_expansion_at
                    FOR UPDATE SKIP LOCKED
                    LIMIT {batchSize}")
                .IgnoreQueryFilters()
                .Select(b => b.Id)
                .ToListAsync(ct);

            if (claimedIds.Count == 0)
            {
                await tx.CommitAsync(ct);
                return [];
            }

            due = await _db.Bookings
                .IgnoreQueryFilters()
                .Include(b => b.MheType)
                .Include(b => b.Locations)
                .Include(b => b.Factory)
                    .ThenInclude(f => f.DispatchConfig)
                .Where(b => claimedIds.Contains(b.Id))
                .ToListAsync(ct);
        }

        var result = new List<DueDispatchBooking>(due.Count);
        foreach (var b in due)
        {
            var cfg = b.Factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = b.FactoryId };
            var pickup = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
            var drop = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);
            if (pickup is null || drop is null) continue;

            var originalNext = b.NextRadiusExpansionAt;
            // Short lease bump prevents parallel worker instances from picking up the same expansion tick before Record executes.
            if (!specificBookingId.HasValue)
            {
                b.NextRadiusExpansionAt = utcNow.AddSeconds(Math.Max(5, cfg.ExpansionIntervalSeconds));
            }

            result.Add(new DueDispatchBooking(
                b.Id,
                b.BookingReference,
                b.FactoryId,
                b.MheTypeId,
                b.MheType.Code,
                b.MheType.Name,
                b.RequiredCapacityKg,
                b.DispatchAttemptNumber,
                b.CurrentSearchRadiusMeters,
                originalNext,
                pickup.Latitude,
                pickup.Longitude,
                new BookingLocationDto("PICKUP", pickup.FactoryLocationId, pickup.Label, pickup.Latitude, pickup.Longitude),
                new BookingLocationDto("DROP", drop.FactoryLocationId, drop.Label, drop.Latitude, drop.Longitude),
                cfg.InitialRadiusMeters,
                cfg.RadiusIncrementMeters,
                cfg.ExpansionIntervalSeconds,
                cfg.MaxRadiusMeters,
                cfg.DriverHeartbeatTtlSeconds,
                cfg.ReNotifyAfterRejection));
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<IReadOnlyList<EligibleDriverCandidate>> FindEligibleDriversAsync(
        DueDispatchBooking booking,
        int radiusMeters,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var hasPostGis = await _postGisProbe.IsPostGisAvailableAsync(_db, ct);
        var heartbeatCutoff = utcNow.AddSeconds(-booking.DriverHeartbeatTtlSeconds);
        var bbox = GeoMath.ComputeBoundingBox(booking.PickupLatitude, booking.PickupLongitude, radiusMeters);

        var distanceClause = hasPostGis
            ? @"ST_DWithin(
                    ST_SetSRID(ST_MakePoint(da.current_longitude, da.current_latitude), 4326)::geography,
                    ST_SetSRID(ST_MakePoint(@pickupLon, @pickupLat), 4326)::geography,
                    @radiusMeters
                )"
            : @"(
                    da.current_latitude BETWEEN @minLat AND @maxLat
                    AND da.current_longitude BETWEEN @minLon AND @maxLon
                    AND (
                        6371000.0 * 2.0 * ASIN(SQRT(LEAST(1.0,
                            POWER(SIN(RADIANS(da.current_latitude - @pickupLat) / 2.0), 2) +
                            COS(RADIANS(@pickupLat)) * COS(RADIANS(da.current_latitude)) *
                            POWER(SIN(RADIANS(da.current_longitude - @pickupLon) / 2.0), 2)
                        )))
                    ) <= @radiusMeters
                )";

        var distanceSelect = hasPostGis
            ? @"ST_Distance(
                    ST_SetSRID(ST_MakePoint(da.current_longitude, da.current_latitude), 4326)::geography,
                    ST_SetSRID(ST_MakePoint(@pickupLon, @pickupLat), 4326)::geography
                )"
            : @"(
                    6371000.0 * 2.0 * ASIN(SQRT(LEAST(1.0,
                        POWER(SIN(RADIANS(da.current_latitude - @pickupLat) / 2.0), 2) +
                        COS(RADIANS(@pickupLat)) * COS(RADIANS(da.current_latitude)) *
                        POWER(SIN(RADIANS(da.current_longitude - @pickupLon) / 2.0), 2)
                    )))
                )";

        var provisionedContextJoin = _authOptions.Value.RequireAuthentication
            ? @"JOIN provisioned_contexts pc
              ON pc.driver_id = d.id
             AND pc.factory_id = @factoryId
             AND pc.context_type = 'DRIVER_PORTAL'
             AND pc.is_revoked = false
             AND (pc.expires_at IS NULL OR pc.expires_at > @utcNow)"
            : string.Empty;

        var capacityFilter = booking.RequiredCapacityKg.HasValue
            ? "AND ma.capacity_kg >= @reqCap"
            : string.Empty;

        var sql = $@"
            SELECT d.id AS driver_id,
                   d.driver_code,
                   da.current_latitude,
                   da.current_longitude,
                   {distanceSelect} AS distance_meters
            FROM drivers d
            JOIN driver_factory_assignments dfa
              ON dfa.driver_id = d.id AND dfa.factory_id = @factoryId AND dfa.is_active = true
            JOIN driver_availability da
              ON da.driver_id = d.id AND da.factory_id = @factoryId
            JOIN driver_qualifications dq
              ON dq.driver_id = d.id AND dq.factory_id = @factoryId AND dq.mhe_type_id = @mheTypeId
            {provisionedContextJoin}
            WHERE d.is_active = true
              AND da.status = 'AVAILABLE'
              AND da.is_online = true
              AND da.current_booking_id IS NULL
              AND da.current_latitude IS NOT NULL
              AND da.current_longitude IS NOT NULL
              AND (da.last_heartbeat_at IS NULL OR da.last_heartbeat_at >= @heartbeatCutoff)
              AND dq.is_active = true
              AND dq.valid_from <= @utcNow
              AND (dq.valid_until IS NULL OR dq.valid_until >= @utcNow)
              AND {distanceClause}
              AND NOT EXISTS (
                  SELECT 1 FROM booking_assignments ba
                  JOIN bookings b2 ON b2.id = ba.booking_id
                  WHERE ba.driver_id = d.id
                    AND ba.assignment_status = 'ACTIVE'
                    AND b2.status NOT IN ('COMPLETED', 'CANCELLED', 'EXPIRED', 'FAILED', 'DRIVER_NOT_FOUND')
              )
              AND (
                  EXISTS (
                      SELECT 1 FROM mhe_assets ma
                      WHERE ma.id = da.current_mhe_asset_id
                        AND ma.factory_id = @factoryId
                        AND ma.mhe_type_id = @mheTypeId
                        AND ma.operational_status = 'OPERATIONAL'
                        AND ma.current_booking_id IS NULL
                        {capacityFilter}
                  )
                  OR EXISTS (
                      SELECT 1 FROM mhe_assets ma
                      WHERE ma.factory_id = @factoryId
                        AND ma.mhe_type_id = @mheTypeId
                        AND ma.operational_status = 'OPERATIONAL'
                        AND ma.availability_status = 'AVAILABLE'
                        AND ma.current_booking_id IS NULL
                        {capacityFilter}
                  )
              )
              AND NOT EXISTS (
                  SELECT 1 FROM booking_driver_notifications bdn
                  WHERE bdn.booking_id = @bookingId
                    AND bdn.dispatch_attempt_number = @attemptNumber
                    AND bdn.driver_id = d.id
              )
            ORDER BY distance_meters ASC;";

        var conn = (NpgsqlConnection)_db.Database.GetDbConnection();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@factoryId", booking.FactoryId);
        cmd.Parameters.AddWithValue("@mheTypeId", booking.MheTypeId);
        cmd.Parameters.AddWithValue("@bookingId", booking.BookingId);
        cmd.Parameters.AddWithValue("@attemptNumber", booking.DispatchAttemptNumber);
        cmd.Parameters.AddWithValue("@pickupLat", booking.PickupLatitude);
        cmd.Parameters.AddWithValue("@pickupLon", booking.PickupLongitude);
        cmd.Parameters.AddWithValue("@radiusMeters", (double)radiusMeters);
        cmd.Parameters.AddWithValue("@utcNow", utcNow.UtcDateTime);
        cmd.Parameters.AddWithValue("@heartbeatCutoff", heartbeatCutoff.UtcDateTime);
        cmd.Parameters.AddWithValue("@minLat", bbox.MinLat);
        cmd.Parameters.AddWithValue("@maxLat", bbox.MaxLat);
        cmd.Parameters.AddWithValue("@minLon", bbox.MinLon);
        cmd.Parameters.AddWithValue("@maxLon", bbox.MaxLon);
        if (booking.RequiredCapacityKg.HasValue)
        {
            cmd.Parameters.Add(new NpgsqlParameter("@reqCap", NpgsqlTypes.NpgsqlDbType.Numeric)
            {
                Value = booking.RequiredCapacityKg.Value
            });
        }

        var candidates = new List<EligibleDriverCandidate>();
        var seenDrivers = new HashSet<Guid>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var driverId = reader.GetGuid(0);
            if (!seenDrivers.Add(driverId)) continue;

            candidates.Add(new EligibleDriverCandidate(
                driverId,
                reader.GetString(1),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetDouble(4)));
        }

        return candidates;
    }

    public async Task<(int NewlyNotifiedCount, int TotalNotifiedCount)> RecordDriverNotificationsAndAdvanceAsync(
        DueDispatchBooking booking,
        int appliedRadiusMeters,
        DateTimeOffset nextExpansionAt,
        IReadOnlyList<EligibleDriverCandidate> newlyMatchedDrivers,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var entity = await _db.Bookings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(b => b.Id == booking.BookingId && b.FactoryId == booking.FactoryId, ct);

        if (entity is null || entity.Status != BookingStatus.SearchingForDriver)
        {
            await tx.RollbackAsync(ct);
            return (0, 0);
        }

        entity.CurrentSearchRadiusMeters = appliedRadiusMeters;
        entity.NextRadiusExpansionAt = nextExpansionAt;
        entity.UpdatedAt = utcNow;

        var existingNotifications = await _db.BookingDriverNotifications
            .IgnoreQueryFilters()
            .Where(n => n.BookingId == booking.BookingId && n.DispatchAttemptNumber == booking.DispatchAttemptNumber)
            .ToListAsync(ct);

        if (_dispatchOptions.Value.UnlimitedSearchUntilAccepted)
        {
            foreach (var existing in existingNotifications.Where(n => n.ResponseStatus == DriverNotificationResponseStatus.Pending))
            {
                existing.ExpiresAt = null;
            }
        }

        var existingNotified = existingNotifications
            .Select(n => n.DriverId)
            .ToHashSet();

        var newlyAdded = 0;
        DateTimeOffset? offerExpiry = _dispatchOptions.Value.UnlimitedSearchUntilAccepted
            ? null
            : nextExpansionAt.AddSeconds(booking.ExpansionIntervalSeconds);

        foreach (var d in newlyMatchedDrivers)
        {
            if (existingNotified.Contains(d.DriverId)) continue;

            _db.BookingDriverNotifications.Add(new BookingDriverNotification
            {
                BookingId = booking.BookingId,
                FactoryId = booking.FactoryId,
                DispatchAttemptNumber = booking.DispatchAttemptNumber,
                DriverId = d.DriverId,
                NotifiedAtRadiusMeters = appliedRadiusMeters,
                DistanceMeters = d.DistanceMeters,
                ResponseStatus = DriverNotificationResponseStatus.Pending,
                NotifiedAt = utcNow,
                ExpiresAt = offerExpiry
            });
            existingNotified.Add(d.DriverId);
            newlyAdded++;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (newlyAdded, existingNotified.Count);
    }

    public async Task<bool> MarkDriverNotFoundAsync(
        Guid factoryId,
        Guid bookingId,
        int finalRadiusMeters,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var entity = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (entity is null || entity.Status != BookingStatus.SearchingForDriver)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        entity.Status = BookingStatus.DriverNotFound;
        entity.NextRadiusExpansionAt = null;
        entity.UpdatedAt = utcNow;

        var pending = await _db.BookingDriverNotifications
            .IgnoreQueryFilters()
            .Where(n => n.BookingId == bookingId && n.ResponseStatus == DriverNotificationResponseStatus.Pending)
            .ToListAsync(ct);
        foreach (var n in pending)
        {
            n.ResponseStatus = DriverNotificationResponseStatus.Expired;
            n.RespondedAt = utcNow;
        }

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = BookingStatus.SearchingForDriver,
            NewStatus = BookingStatus.DriverNotFound,
            ActorType = ActorType.SystemWorker,
            ActorId = "DYNAMIC_DISPATCH",
            Reason = $"No driver accepted up to {finalRadiusMeters}m search radius.",
            OccurredAt = utcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}

public sealed class AtomicBookingAcceptanceRepository : IAtomicBookingAcceptanceRepository
{
    private readonly MheDbContext _db;

    public AtomicBookingAcceptanceRepository(MheDbContext db) => _db = db;

    public async Task<AtomicAcceptOutcome> TryAcceptBookingAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        try
        {
            // Canonical Lock 1: Booking
            var booking = await _db.Bookings
                .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (booking is null)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("BOOKING_NOT_FOUND", "Booking does not exist in authorized factory.", 404), null, null, []);
            }

            if (booking.Status != BookingStatus.SearchingForDriver)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("BOOKING_ALREADY_ASSIGNED", $"Booking is no longer available (status: {booking.Status}).", 409), null, null, []);
            }

            // Canonical Lock 2: DriverAvailability
            var driverAvail = await _db.DriverAvailabilities
                .FromSqlInterpolated($"SELECT * FROM driver_availability WHERE factory_id = {factoryId} AND driver_id = {driverId} FOR UPDATE")
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(ct);

            if (driverAvail is null || !driverAvail.IsOnline || driverAvail.Status != DriverAvailabilityStatus.Available || driverAvail.CurrentBookingId is not null)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("DRIVER_NOT_AVAILABLE", "Driver is offline, unavailable, or already assigned to an active booking.", 409), null, null, []);
            }

            var hasQualification = await _db.DriverQualifications
                .IgnoreQueryFilters()
                .AnyAsync(q => q.FactoryId == factoryId
                    && q.DriverId == driverId
                    && q.MheTypeId == booking.MheTypeId
                    && q.IsActive
                    && q.ValidFrom <= utcNow
                    && (q.ValidUntil == null || q.ValidUntil >= utcNow), ct);

            if (!hasQualification)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("DRIVER_NOT_QUALIFIED", "Driver lacks active qualification for the requested MHE type.", 403), null, null, []);
            }

            var notification = await _db.BookingDriverNotifications
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(n => n.BookingId == bookingId
                    && n.DispatchAttemptNumber == booking.DispatchAttemptNumber
                    && n.DriverId == driverId, ct);

            if (notification is null)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("OFFER_NOT_SENT_TO_DRIVER", "This booking was not dispatched to this driver.", 403), null, null, []);
            }

            if (notification.ResponseStatus == DriverNotificationResponseStatus.Rejected)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("OFFER_PREVIOUSLY_REJECTED", "You already rejected this booking request.", 409), null, null, []);
            }

            // Canonical Lock 3: Compatible operational MheAsset (prefer driver's current checked-out compatible asset, else pool asset)
            MheAsset? allocatedAsset = null;
            if (driverAvail.CurrentMheAssetId.HasValue)
            {
                var checkedOutId = driverAvail.CurrentMheAssetId.Value;
                var candidate = await _db.MheAssets
                    .FromSqlInterpolated($"SELECT * FROM mhe_assets WHERE id = {checkedOutId} AND factory_id = {factoryId} FOR UPDATE")
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(ct);

                if (candidate is not null
                    && candidate.MheTypeId == booking.MheTypeId
                    && candidate.OperationalStatus == MheOperationalStatus.Operational
                    && candidate.CurrentBookingId is null
                    && (!booking.RequiredCapacityKg.HasValue || candidate.CapacityKg >= booking.RequiredCapacityKg.Value))
                {
                    allocatedAsset = candidate;
                }
            }

            if (allocatedAsset is null)
            {
                if (booking.RequiredCapacityKg.HasValue)
                {
                    var reqCap = booking.RequiredCapacityKg.Value;
                    allocatedAsset = await _db.MheAssets
                        .FromSqlInterpolated($@"
                            SELECT * FROM mhe_assets
                            WHERE factory_id = {factoryId}
                              AND mhe_type_id = {booking.MheTypeId}
                              AND operational_status = 'OPERATIONAL'
                              AND availability_status = 'AVAILABLE'
                              AND current_booking_id IS NULL
                              AND capacity_kg >= {reqCap}
                            ORDER BY id
                            FOR UPDATE SKIP LOCKED
                            LIMIT 1")
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(ct);
                }
                else
                {
                    allocatedAsset = await _db.MheAssets
                        .FromSqlInterpolated($@"
                            SELECT * FROM mhe_assets
                            WHERE factory_id = {factoryId}
                              AND mhe_type_id = {booking.MheTypeId}
                              AND operational_status = 'OPERATIONAL'
                              AND availability_status = 'AVAILABLE'
                              AND current_booking_id IS NULL
                            ORDER BY id
                            FOR UPDATE SKIP LOCKED
                            LIMIT 1")
                        .IgnoreQueryFilters()
                        .FirstOrDefaultAsync(ct);
                }
            }

            if (allocatedAsset is null)
            {
                await tx.RollbackAsync(ct);
                return new(false, new("NO_COMPATIBLE_MHE_AVAILABLE", "No compatible operational MHE unit is available in this factory.", 409), null, null, []);
            }

            // Atomic state updates
            booking.Status = BookingStatus.Accepted;
            booking.AssignedDriverId = driverId;
            booking.AllocatedMheAssetId = allocatedAsset.Id;
            booking.AcceptedAt = utcNow;
            booking.NextRadiusExpansionAt = null;
            booking.UpdatedAt = utcNow;

            allocatedAsset.AvailabilityStatus = MheAvailabilityStatus.Allocated;
            allocatedAsset.CurrentBookingId = booking.Id;
            allocatedAsset.UpdatedAt = utcNow;

            driverAvail.Status = DriverAvailabilityStatus.OnTrip;
            driverAvail.CurrentBookingId = booking.Id;
            driverAvail.CurrentMheAssetId = allocatedAsset.Id;
            driverAvail.LastHeartbeatAt = utcNow;
            if (driverAvail.CurrentLatitude.HasValue
                && driverAvail.CurrentLongitude.HasValue
                && (driverAvail.LastLocationAt is null || (utcNow - driverAvail.LastLocationAt.Value).TotalSeconds > 120))
            {
                driverAvail.LastLocationAt = utcNow;
            }
            driverAvail.UpdatedAt = utcNow;

            _db.BookingAssignments.Add(new BookingAssignment
            {
                BookingId = booking.Id,
                FactoryId = factoryId,
                DriverId = driverId,
                MheAssetId = allocatedAsset.Id,
                AssignmentStatus = AssignmentStatus.Active,
                AssignedAt = utcNow
            });

            _db.BookingStatusHistories.Add(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FactoryId = factoryId,
                PreviousStatus = BookingStatus.SearchingForDriver,
                NewStatus = BookingStatus.Accepted,
                ActorType = ActorType.DriverPortal,
                ActorId = driverId.ToString(),
                Reason = $"Accepted atomically; MHE asset {allocatedAsset.AssetNumber} allocated.",
                OccurredAt = utcNow
            });

            notification.ResponseStatus = DriverNotificationResponseStatus.Accepted;
            notification.RespondedAt = utcNow;

            var losingNotifications = await _db.BookingDriverNotifications
                .IgnoreQueryFilters()
                .Where(n => n.BookingId == booking.Id
                    && n.DriverId != driverId
                    && n.ResponseStatus == DriverNotificationResponseStatus.Pending)
                .ToListAsync(ct);

            var losingDriverIds = losingNotifications.Select(n => n.DriverId).Distinct().ToList();
            foreach (var loser in losingNotifications)
            {
                loser.ResponseStatus = DriverNotificationResponseStatus.Superseded;
                loser.RespondedAt = utcNow;
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            // Reload full graph for DTO projections
            var fullBooking = await _db.Bookings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(b => b.MheType)
                .Include(b => b.AllocatedMheAsset)
                .Include(b => b.AssignedDriver)
                .Include(b => b.Locations)
                .Include(b => b.Routes)
                .Include(b => b.StatusHistory)
                .Include(b => b.DriverNotifications)
                .Include(b => b.Factory)
                    .ThenInclude(f => f.DispatchConfig)
                .FirstAsync(b => b.Id == booking.Id, ct);

            var userDto = BookingMapper.ToUserSafeDto(fullBooking, fullBooking.Factory.DispatchConfig);
            if (userDto.AssignedDriver is not null)
            {
                userDto = userDto with
                {
                    AssignedDriver = userDto.AssignedDriver with
                    {
                        CurrentLatitude = driverAvail.CurrentLatitude,
                        CurrentLongitude = driverAvail.CurrentLongitude,
                        LastLocationAt = driverAvail.LastLocationAt
                    }
                };
            }

            var pickupLoc = userDto.Pickup;
            var dropLoc = userDto.Drop;
            var driverAcceptDto = new AcceptBookingResponseDto(
                fullBooking.Id,
                fullBooking.BookingReference,
                userDto.Status,
                userDto.AllocatedMheAsset!,
                pickupLoc,
                dropLoc,
                null,
                utcNow);

            return new(true, DomainError.None, userDto, driverAcceptDto, losingDriverIds);
        }
        catch (DbUpdateException)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_CONCURRENCY_CONFLICT", "Booking or MHE asset was concurrently assigned.", 409), null, null, []);
        }
    }

    public async Task<bool> RejectBookingOfferAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        string? reason,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        var notif = await _db.BookingDriverNotifications
            .Where(n => n.FactoryId == factoryId
                && n.BookingId == bookingId
                && n.DriverId == driverId
                && n.ResponseStatus == DriverNotificationResponseStatus.Pending)
            .OrderByDescending(n => n.DispatchAttemptNumber)
            .FirstOrDefaultAsync(ct);

        if (notif is null) return false;

        notif.ResponseStatus = DriverNotificationResponseStatus.Rejected;
        notif.RejectionReason = reason?.Trim();
        notif.RespondedAt = utcNow;
        await _db.SaveChangesAsync(ct);
        return true;
    }
}
