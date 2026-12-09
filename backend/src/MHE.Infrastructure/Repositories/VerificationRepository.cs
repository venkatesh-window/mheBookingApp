using Microsoft.EntityFrameworkCore;
using MHE.Application.DTOs;
using MHE.Application.Modules.Verification;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.StateMachine;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class VerificationRepository : IVerificationRepository
{
    private readonly MheDbContext _db;

    public VerificationRepository(MheDbContext db) => _db = db;

    public async Task<StartPickupRouteResult> StartPickupRouteAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), default, default, false);
        }

        if (booking.AssignedDriverId != driverId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_DRIVER_MISMATCH", "Booking is not assigned to the current driver.", 403), booking.Status, booking.Status, false);
        }

        if (booking.Status == BookingStatus.EnRouteToPickup)
        {
            await tx.RollbackAsync(ct);
            return new(true, DomainError.None, BookingStatus.EnRouteToPickup, BookingStatus.EnRouteToPickup, false);
        }

        var check = BookingStateMachine.ValidateTransition(booking.Status, BookingStatus.EnRouteToPickup, booking.PickupVerifiedAt, false);
        if (check.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, check.Error, booking.Status, booking.Status, false);
        }

        var prev = booking.Status;
        booking.Status = BookingStatus.EnRouteToPickup;
        booking.UpdatedAt = utcNow;

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.EnRouteToPickup,
            ActorType = ActorType.DriverPortal,
            ActorId = driverId.ToString(),
            Reason = "Driver started navigation to pickup location",
            OccurredAt = utcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(true, DomainError.None, prev, BookingStatus.EnRouteToPickup, true);
    }

    public async Task<ArriveAtPickupResult> ArriveAtPickupAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DriverArrivalRequestDto request,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), default, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (booking.AssignedDriverId != driverId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_DRIVER_MISMATCH", "Booking is not assigned to the current driver.", 403), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (booking.Status == BookingStatus.OtpPending || booking.Status == BookingStatus.ArrivedAtPickup)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_OTP_ALREADY_PENDING", "Pickup arrival has already been recorded and an OTP is pending.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (booking.PickupVerifiedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_ALREADY_VERIFIED", "Pickup OTP has already been verified for this booking.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (booking.Status is not (BookingStatus.Accepted or BookingStatus.EnRouteToPickup))
        {
            await tx.RollbackAsync(ct);
            return new(false, new("INVALID_STATE_TRANSITION", $"Cannot arrive at pickup from booking state '{booking.Status}'.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (!booking.AllocatedMheAssetId.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_NOT_ALLOCATED", "Booking does not have an allocated MHE unit.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        if (request.MheAssetId.HasValue && request.MheAssetId.Value != booking.AllocatedMheAssetId.Value)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver's reported MHE unit does not match the booking's allocated MHE unit.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        var driverAvail = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);

        if (driverAvail is null || driverAvail.CurrentMheAssetId != booking.AllocatedMheAssetId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver does not currently have the booking's allocated MHE unit checked out.", 409), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        var pickupLoc = await _db.BookingLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.BookingId == bookingId && l.Role == BookingLocationRole.Pickup, ct);

        if (pickupLoc is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_LOCATIONS_MISSING", "Booking pickup location was not found.", 422), booking.Status, 0, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        var distance = GeoMath.HaversineMeters(request.Latitude, request.Longitude, pickupLoc.Latitude, pickupLoc.Longitude);
        if (distance > config.PickupGeofenceRadiusMeters)
        {
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OUTSIDE_PICKUP_GEOFENCE", $"Driver is {distance:F1}m from pickup, outside allowed geofence of {config.PickupGeofenceRadiusMeters:F1}m.", 422),
                booking.Status,
                distance,
                default,
                Guid.Empty,
                null,
                default,
                default,
                0,
                0,
                null);
        }

        var checkArrived = BookingStateMachine.ValidateTransition(booking.Status, BookingStatus.ArrivedAtPickup, booking.PickupVerifiedAt, false);
        var checkOtpPending = BookingStateMachine.ValidateTransition(BookingStatus.ArrivedAtPickup, BookingStatus.OtpPending, booking.PickupVerifiedAt, false);
        if (checkArrived.IsFailure || checkOtpPending.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, checkArrived.IsFailure ? checkArrived.Error : checkOtpPending.Error, booking.Status, distance, default, Guid.Empty, null, default, default, 0, 0, null);
        }

        // Supersede any existing unconsumed OTPs
        var activeOtps = await _db.DeliveryOtps
            .IgnoreQueryFilters()
            .Where(o => o.FactoryId == factoryId && o.BookingId == bookingId && o.ConsumedAt == null && o.SupersededAt == null)
            .ToListAsync(ct);

        var nextSeq = 1;
        var priorMaxSeq = await _db.DeliveryOtps
            .IgnoreQueryFilters()
            .Where(o => o.FactoryId == factoryId && o.BookingId == bookingId)
            .Select(o => (int?)o.GenerationSequence)
            .MaxAsync(ct);
        if (priorMaxSeq.HasValue)
            nextSeq = priorMaxSeq.Value + 1;

        foreach (var existing in activeOtps)
        {
            existing.SupersededAt = utcNow;
        }

        var plainOtp = crypto.GenerateSixDigitOtp();
        var salt = crypto.GenerateSalt();
        var hash = crypto.ComputeHash(bookingId, salt, plainOtp);
        var otpId = Guid.NewGuid();
        var expiresAt = utcNow.AddSeconds(config.OtpTtlSeconds);
        var cooldownUntil = utcNow.AddSeconds(config.OtpResendCooldownSeconds);

        _db.DeliveryOtps.Add(new DeliveryOtp
        {
            Id = otpId,
            BookingId = bookingId,
            FactoryId = factoryId,
            DriverId = driverId,
            OtpSalt = salt,
            OtpHash = hash,
            GenerationSequence = nextSeq,
            AttemptCount = 0,
            MaxAttempts = config.OtpMaxAttempts,
            ExpiresAt = expiresAt,
            CooldownUntil = cooldownUntil,
            IsLocked = false,
            CreatedAt = utcNow
        });

        var prev = booking.Status;
        booking.ArrivedAtPickupAt = utcNow;
        booking.Status = BookingStatus.OtpPending;
        booking.UpdatedAt = utcNow;

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.ArrivedAtPickup,
            ActorType = ActorType.DriverPortal,
            ActorId = driverId.ToString(),
            Reason = $"Arrived at pickup within geofence ({distance:F1}m)",
            OccurredAt = utcNow
        });

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = BookingStatus.ArrivedAtPickup,
            NewStatus = BookingStatus.OtpPending,
            ActorType = ActorType.SystemWorker,
            ActorId = "OTP_SERVICE",
            Reason = "Pickup OTP issued to authorized user portal",
            OccurredAt = utcNow
        });

        var clientTs = request.ClientTimestampUtc.ToUniversalTime();
        if (driverAvail.LastLocationAt is null || clientTs >= driverAvail.LastLocationAt.Value)
        {
            driverAvail.CurrentLatitude = request.Latitude;
            driverAvail.CurrentLongitude = request.Longitude;
            driverAvail.LastLocationAt = clientTs;
            driverAvail.LastHeartbeatAt = utcNow;
            driverAvail.UpdatedAt = utcNow;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(
            true,
            DomainError.None,
            prev,
            distance,
            utcNow,
            otpId,
            plainOtp,
            expiresAt,
            cooldownUntil,
            config.OtpMaxAttempts,
            nextSeq,
            booking.ProvisionedContextId);
    }

    public Task<DeliveryOtp?> GetLatestOtpForBookingAsync(
        Guid factoryId,
        Guid bookingId,
        CancellationToken ct = default) =>
        _db.DeliveryOtps
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.FactoryId == factoryId && o.BookingId == bookingId)
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.GenerationSequence)
            .FirstOrDefaultAsync(ct);

    public async Task<ResendOtpResult> ResendPickupOtpAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), Guid.Empty, null, default, default, 0, 0, null, null);
        }

        if (!isAdmin
            && booking.ProvisionedContextId.HasValue
            && callerProvisionedContextId.HasValue
            && booking.ProvisionedContextId.Value != callerProvisionedContextId.Value)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("UNAUTHORIZED_OTP_REQUESTER", "Only the authorized booking creator context may resend OTP.", 403), Guid.Empty, null, default, default, 0, 0, null, null);
        }

        if (booking.PickupVerifiedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_ALREADY_VERIFIED", "Pickup OTP has already been verified.", 409), Guid.Empty, null, default, default, 0, 0, null, null);
        }

        if (booking.Status != BookingStatus.OtpPending)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("OTP_RESEND_NOT_ALLOWED", $"OTP resend is only allowed in OTP_PENDING state (current: '{booking.Status}').", 409), Guid.Empty, null, default, default, 0, 0, null, null);
        }

        var existingOtps = await _db.DeliveryOtps
            .FromSqlInterpolated($"SELECT * FROM delivery_otps WHERE factory_id = {factoryId} AND booking_id = {bookingId} FOR UPDATE")
            .IgnoreQueryFilters()
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.GenerationSequence)
            .ToListAsync(ct);

        var latest = existingOtps.FirstOrDefault();
        if (latest is not null && latest.CooldownUntil.HasValue && latest.CooldownUntil.Value > utcNow)
        {
            var waitSec = Math.Max(1, (int)Math.Ceiling((latest.CooldownUntil.Value - utcNow).TotalSeconds));
            await tx.RollbackAsync(ct);
            return new(false, new("OTP_RESEND_COOLDOWN_ACTIVE", $"Please wait {waitSec}s before requesting a new pickup OTP.", 429), Guid.Empty, null, default, default, 0, 0, null, null);
        }

        foreach (var existing in existingOtps.Where(o => o.ConsumedAt == null && o.SupersededAt == null))
        {
            existing.SupersededAt = utcNow;
        }

        var nextSeq = (latest?.GenerationSequence ?? 0) + 1;
        var plainOtp = crypto.GenerateSixDigitOtp();
        var salt = crypto.GenerateSalt();
        var hash = crypto.ComputeHash(bookingId, salt, plainOtp);
        var otpId = Guid.NewGuid();
        var expiresAt = utcNow.AddSeconds(config.OtpTtlSeconds);
        var cooldownUntil = utcNow.AddSeconds(config.OtpResendCooldownSeconds);

        _db.DeliveryOtps.Add(new DeliveryOtp
        {
            Id = otpId,
            BookingId = bookingId,
            FactoryId = factoryId,
            DriverId = booking.AssignedDriverId,
            OtpSalt = salt,
            OtpHash = hash,
            GenerationSequence = nextSeq,
            AttemptCount = 0,
            MaxAttempts = config.OtpMaxAttempts,
            ExpiresAt = expiresAt,
            CooldownUntil = cooldownUntil,
            IsLocked = false,
            CreatedAt = utcNow
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(
            true,
            DomainError.None,
            otpId,
            plainOtp,
            expiresAt,
            cooldownUntil,
            config.OtpMaxAttempts,
            nextSeq,
            booking.AssignedDriverId,
            booking.ProvisionedContextId);
    }

    public async Task<VerifyOtpRepoResult> VerifyPickupOtpAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        VerifyPickupOtpRequestDto request,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), false, 0, 0, false, null, null, null, null, null, null);
        }

        if (booking.AssignedDriverId != driverId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_DRIVER_MISMATCH", "Booking is not assigned to the current driver.", 403), false, 0, 0, false, null, null, null, null, null, null);
        }

        if (booking.PickupVerifiedAt.HasValue
            || booking.Status is BookingStatus.PickupVerified or BookingStatus.EnRouteToDestination or BookingStatus.ArrivedAtDestination or BookingStatus.Completed)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_ALREADY_VERIFIED", "Pickup OTP has already been verified.", 409), false, 0, 0, false, null, null, null, booking.PickupVerifiedAt, null, null);
        }

        if (booking.Status != BookingStatus.OtpPending)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("OTP_NOT_PENDING", $"Booking is in status '{booking.Status}' and is not awaiting pickup OTP.", 409), false, 0, 0, false, null, null, null, null, null, null);
        }

        var otp = await _db.DeliveryOtps
            .FromSqlInterpolated($@"
                SELECT * FROM delivery_otps
                WHERE factory_id = {factoryId}
                  AND booking_id = {bookingId}
                  AND superseded_at IS NULL
                ORDER BY created_at DESC, generation_sequence DESC
                LIMIT 1
                FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (otp is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("NO_ACTIVE_OTP", "No active pickup OTP exists for this booking.", 409), false, 0, 0, false, null, null, null, null, null, null);
        }

        if (otp.ConsumedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("OTP_ALREADY_USED", "This pickup OTP has already been consumed.", 409), false, otp.AttemptCount, otp.MaxAttempts, otp.IsLocked, otp.LockedUntil, otp.ExpiresAt, otp.CooldownUntil, null, null, null);
        }

        if (otp.IsLocked && otp.LockedUntil.HasValue && otp.LockedUntil.Value > utcNow)
        {
            var waitSec = Math.Max(1, (int)Math.Ceiling((otp.LockedUntil.Value - utcNow).TotalSeconds));
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OTP_LOCKED", $"Maximum verification attempts exceeded. Retry locked for {waitSec}s or request OTP regeneration from user.", 423),
                true,
                otp.AttemptCount,
                otp.MaxAttempts,
                true,
                otp.LockedUntil,
                otp.ExpiresAt,
                otp.CooldownUntil,
                null,
                null,
                null);
        }

        if (otp.IsLocked && (!otp.LockedUntil.HasValue || otp.LockedUntil.Value <= utcNow))
        {
            // Lockout window elapsed cleanly? Keep locked if AttemptCount >= MaxAttempts unless new OTP requested, OR expire lockout cleanly?
            // Keeping locked once max attempts exhausted enforces "Lock or require OTP regeneration after exceeded attempts" deterministically!
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OTP_LOCKED", "Maximum OTP verification attempts exceeded. Request a new OTP from the employee User Portal.", 423),
                true,
                otp.AttemptCount,
                otp.MaxAttempts,
                true,
                otp.LockedUntil,
                otp.ExpiresAt,
                otp.CooldownUntil,
                null,
                null,
                null);
        }

        if (otp.ExpiresAt <= utcNow)
        {
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OTP_EXPIRED", "Pickup OTP has expired. Ask the employee to resend a fresh OTP.", 410),
                false,
                otp.AttemptCount,
                otp.MaxAttempts,
                false,
                null,
                otp.ExpiresAt,
                otp.CooldownUntil,
                null,
                null,
                null);
        }

        if (!crypto.VerifyHash(bookingId, otp.OtpSalt, request.OtpCode, otp.OtpHash))
        {
            otp.AttemptCount += 1;
            var lockedNow = otp.AttemptCount >= otp.MaxAttempts;
            if (lockedNow)
            {
                otp.IsLocked = true;
                otp.LockedUntil = utcNow.AddSeconds(config.OtpLockoutSeconds);
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            var remaining = Math.Max(0, otp.MaxAttempts - otp.AttemptCount);
            var err = lockedNow
                ? new DomainError("OTP_LOCKED", $"Maximum verification attempts ({otp.MaxAttempts}) reached. OTP locked for {config.OtpLockoutSeconds}s or until regenerated.", 423)
                : new DomainError("INVALID_PICKUP_OTP", $"Invalid pickup OTP. {remaining} attempt(s) remaining.", 401);

            return new(
                false,
                err,
                true,
                otp.AttemptCount,
                otp.MaxAttempts,
                otp.IsLocked,
                otp.LockedUntil,
                otp.ExpiresAt,
                otp.CooldownUntil,
                null,
                null,
                null);
        }

        // Valid OTP match -> consume OTP, record DeliveryVerification, advance state machine
        var existingVerification = await _db.DeliveryVerifications
            .IgnoreQueryFilters()
            .AnyAsync(v => v.BookingId == bookingId && v.VerificationStage == VerificationStage.Pickup, ct);
        if (existingVerification)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_ALREADY_VERIFIED", "Pickup verification record already exists.", 409), false, otp.AttemptCount, otp.MaxAttempts, false, null, otp.ExpiresAt, otp.CooldownUntil, null, null, null);
        }

        var checkVerified = BookingStateMachine.ValidateTransition(booking.Status, BookingStatus.PickupVerified, booking.PickupVerifiedAt, config.RequireEmployeeDeliveryConfirmation);
        var checkEnRoute = BookingStateMachine.ValidateTransition(BookingStatus.PickupVerified, BookingStatus.EnRouteToDestination, utcNow, config.RequireEmployeeDeliveryConfirmation);
        if (checkVerified.IsFailure || checkEnRoute.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, checkVerified.IsFailure ? checkVerified.Error : checkEnRoute.Error, false, otp.AttemptCount, otp.MaxAttempts, false, null, otp.ExpiresAt, otp.CooldownUntil, null, null, null);
        }

        otp.ConsumedAt = utcNow;
        booking.PickupVerifiedAt = utcNow;
        booking.Status = BookingStatus.EnRouteToDestination;
        booking.UpdatedAt = utcNow;

        _db.DeliveryVerifications.Add(new DeliveryVerification
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            VerificationStage = VerificationStage.Pickup,
            VerifiedByDriverId = driverId,
            ConfirmedByActor = $"DRIVER:{driverId}",
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            VerifiedAt = utcNow
        });

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = BookingStatus.OtpPending,
            NewStatus = BookingStatus.PickupVerified,
            ActorType = ActorType.DriverPortal,
            ActorId = driverId.ToString(),
            Reason = "Pickup OTP verified accurately",
            OccurredAt = utcNow
        });

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = BookingStatus.PickupVerified,
            NewStatus = BookingStatus.EnRouteToDestination,
            ActorType = ActorType.SystemWorker,
            ActorId = "DISPATCH_LIFECYCLE",
            Reason = "Pickup verified; destination delivery leg activated",
            OccurredAt = utcNow
        });

        var pickupLoc = await _db.BookingLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.BookingId == bookingId && l.Role == BookingLocationRole.Pickup, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(
            true,
            DomainError.None,
            false,
            otp.AttemptCount,
            otp.MaxAttempts,
            false,
            null,
            otp.ExpiresAt,
            otp.CooldownUntil,
            utcNow,
            pickupLoc?.Latitude,
            pickupLoc?.Longitude);
    }

    public async Task<ArriveDestinationRepoResult> ArriveAtDestinationAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DriverArrivalRequestDto request,
        FactoryDispatchConfig config,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), default, 0, default, false);
        }

        if (booking.AssignedDriverId != driverId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_DRIVER_MISMATCH", "Booking is not assigned to the current driver.", 403), booking.Status, 0, default, false);
        }

        if (!booking.PickupVerifiedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_NOT_VERIFIED", "Pickup OTP must be verified before arriving at destination.", 409), booking.Status, 0, default, false);
        }

        var dropLoc = await _db.BookingLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.BookingId == bookingId && l.Role == BookingLocationRole.Drop, ct);

        if (dropLoc is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_LOCATIONS_MISSING", "Booking drop location was not found.", 422), booking.Status, 0, default, false);
        }

        var distance = GeoMath.HaversineMeters(request.Latitude, request.Longitude, dropLoc.Latitude, dropLoc.Longitude);
        if (booking.Status == BookingStatus.ArrivedAtDestination)
        {
            await tx.RollbackAsync(ct);
            return new(true, DomainError.None, BookingStatus.ArrivedAtDestination, distance, booking.ArrivedAtDestinationAt ?? utcNow, false);
        }

        var check = BookingStateMachine.ValidateTransition(booking.Status, BookingStatus.ArrivedAtDestination, booking.PickupVerifiedAt, config.RequireEmployeeDeliveryConfirmation);
        if (check.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, check.Error, booking.Status, distance, default, false);
        }

        if (request.MheAssetId.HasValue && request.MheAssetId.Value != booking.AllocatedMheAssetId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver MHE unit does not match allocated booking MHE unit.", 409), booking.Status, distance, default, false);
        }

        var driverAvail = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);

        if (driverAvail is null || driverAvail.CurrentMheAssetId != booking.AllocatedMheAssetId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver does not have the booking's allocated MHE unit checked out.", 409), booking.Status, distance, default, false);
        }

        if (distance > config.DeliveryGeofenceRadiusMeters)
        {
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OUTSIDE_DELIVERY_GEOFENCE", $"Driver is {distance:F1}m from drop location, outside allowed geofence of {config.DeliveryGeofenceRadiusMeters:F1}m.", 422),
                booking.Status,
                distance,
                default,
                false);
        }

        var prev = booking.Status;
        booking.ArrivedAtDestinationAt = utcNow;
        booking.Status = BookingStatus.ArrivedAtDestination;
        booking.UpdatedAt = utcNow;

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.ArrivedAtDestination,
            ActorType = ActorType.DriverPortal,
            ActorId = driverId.ToString(),
            Reason = $"Arrived at drop destination within geofence ({distance:F1}m)",
            OccurredAt = utcNow
        });

        var clientTs = request.ClientTimestampUtc.ToUniversalTime();
        if (driverAvail.LastLocationAt is null || clientTs >= driverAvail.LastLocationAt.Value)
        {
            driverAvail.CurrentLatitude = request.Latitude;
            driverAvail.CurrentLongitude = request.Longitude;
            driverAvail.LastLocationAt = clientTs;
            driverAvail.LastHeartbeatAt = utcNow;
            driverAvail.UpdatedAt = utcNow;
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(true, DomainError.None, prev, distance, utcNow, true);
    }

    public async Task<DeliverRepoResult> CompleteDeliveryByDriverAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        CompleteDeliveryRequestDto request,
        FactoryDispatchConfig config,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), default, default, false, 0, default, default, null, null, null);
        }

        if (booking.AssignedDriverId != driverId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_DRIVER_MISMATCH", "Booking is not assigned to the current driver.", 403), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        if (!booking.PickupVerifiedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_NOT_VERIFIED", "Pickup OTP must be verified before completing delivery.", 409), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        if (booking.Status == BookingStatus.Completed)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_ALREADY_COMPLETED", "Booking delivery has already been completed.", 409), booking.Status, booking.Status, false, 0, booking.ArrivedAtDestinationAt ?? utcNow, booking.DriverDeliverySubmittedAt ?? utcNow, booking.CompletedAt, null, driverId);
        }

        if (booking.DriverDeliverySubmittedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("DUPLICATE_DELIVERY_SUBMISSION", "Driver delivery submission has already been recorded and awaits employee confirmation.", 409), booking.Status, booking.Status, true, 0, booking.ArrivedAtDestinationAt ?? utcNow, booking.DriverDeliverySubmittedAt.Value, null, null, driverId);
        }

        if (booking.Status is not (BookingStatus.EnRouteToDestination or BookingStatus.ArrivedAtDestination))
        {
            await tx.RollbackAsync(ct);
            return new(false, new("INVALID_STATE_TRANSITION", $"Cannot complete delivery from status '{booking.Status}'.", 409), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        if (request.MheAssetId.HasValue && request.MheAssetId.Value != booking.AllocatedMheAssetId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver MHE unit does not match booking allocated MHE unit.", 409), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        var driverAvail = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.DriverId == driverId, ct);

        if (driverAvail is null || driverAvail.CurrentMheAssetId != booking.AllocatedMheAssetId)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("MHE_MISMATCH", "Driver does not have the booking's allocated MHE unit checked out.", 409), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        var dropLoc = await _db.BookingLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.BookingId == bookingId && l.Role == BookingLocationRole.Drop, ct);

        if (dropLoc is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_LOCATIONS_MISSING", "Booking drop location is missing.", 422), booking.Status, booking.Status, false, 0, default, default, null, null, driverId);
        }

        var distance = GeoMath.HaversineMeters(request.Latitude, request.Longitude, dropLoc.Latitude, dropLoc.Longitude);
        if (distance > config.DeliveryGeofenceRadiusMeters)
        {
            await tx.RollbackAsync(ct);
            return new(
                false,
                new("OUTSIDE_DELIVERY_GEOFENCE", $"Driver is {distance:F1}m from drop location, outside allowed delivery geofence of {config.DeliveryGeofenceRadiusMeters:F1}m.", 422),
                booking.Status,
                booking.Status,
                false,
                distance,
                default,
                default,
                null,
                null,
                driverId);
        }

        var prev = booking.Status;
        var arrivedAt = booking.ArrivedAtDestinationAt ?? utcNow;
        booking.ArrivedAtDestinationAt = arrivedAt;
        booking.DriverDeliverySubmittedAt = utcNow;
        booking.UpdatedAt = utcNow;

        var clientTs = request.ClientTimestampUtc.ToUniversalTime();
        if (driverAvail.LastLocationAt is null || clientTs >= driverAvail.LastLocationAt.Value)
        {
            driverAvail.CurrentLatitude = request.Latitude;
            driverAvail.CurrentLongitude = request.Longitude;
            driverAvail.LastLocationAt = clientTs;
            driverAvail.LastHeartbeatAt = utcNow;
        }

        if (config.RequireEmployeeDeliveryConfirmation)
        {
            if (prev == BookingStatus.EnRouteToDestination)
            {
                var checkArr = BookingStateMachine.ValidateTransition(prev, BookingStatus.ArrivedAtDestination, booking.PickupVerifiedAt, true);
                if (checkArr.IsFailure)
                {
                    await tx.RollbackAsync(ct);
                    return new(false, checkArr.Error, prev, prev, false, distance, arrivedAt, default, null, null, driverId);
                }

                booking.Status = BookingStatus.ArrivedAtDestination;
                _db.BookingStatusHistories.Add(new BookingStatusHistory
                {
                    BookingId = bookingId,
                    FactoryId = factoryId,
                    PreviousStatus = prev,
                    NewStatus = BookingStatus.ArrivedAtDestination,
                    ActorType = ActorType.DriverPortal,
                    ActorId = driverId.ToString(),
                    Reason = string.IsNullOrWhiteSpace(request.CompletionNotes)
                        ? "Driver arrived and submitted delivery; awaiting employee confirmation"
                        : $"Driver submitted delivery ({request.CompletionNotes.Trim()}); awaiting employee confirmation",
                    OccurredAt = utcNow
                });
            }

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return new(
                true,
                DomainError.None,
                prev,
                BookingStatus.ArrivedAtDestination,
                true,
                distance,
                arrivedAt,
                utcNow,
                null,
                null,
                driverId);
        }

        var existingDeliveryVerif = await _db.DeliveryVerifications
            .IgnoreQueryFilters()
            .AnyAsync(v => v.BookingId == bookingId && v.VerificationStage == VerificationStage.Delivery, ct);
        if (existingDeliveryVerif)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_ALREADY_COMPLETED", "Delivery verification record already exists.", 409), prev, prev, false, distance, arrivedAt, utcNow, null, null, driverId);
        }

        var checkComplete = BookingStateMachine.ValidateTransition(prev, BookingStatus.Completed, booking.PickupVerifiedAt, false);
        if (checkComplete.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, checkComplete.Error, prev, prev, false, distance, arrivedAt, default, null, null, driverId);
        }

        var confirmedBy = $"DRIVER:{driverId}";
        booking.Status = BookingStatus.Completed;
        booking.DeliveryConfirmedAt = utcNow;
        booking.CompletedAt = utcNow;

        _db.DeliveryVerifications.Add(new DeliveryVerification
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            VerificationStage = VerificationStage.Delivery,
            VerifiedByDriverId = driverId,
            ConfirmedByActor = confirmedBy,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            VerifiedAt = utcNow
        });

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.Completed,
            ActorType = ActorType.DriverPortal,
            ActorId = driverId.ToString(),
            Reason = string.IsNullOrWhiteSpace(request.CompletionNotes)
                ? $"Delivery completed within drop geofence ({distance:F1}m)"
                : $"Delivery completed: {request.CompletionNotes.Trim()}",
            OccurredAt = utcNow
        });

        await ReleaseBookingResourcesAsync(factoryId, booking, utcNow, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(
            true,
            DomainError.None,
            prev,
            BookingStatus.Completed,
            false,
            distance,
            arrivedAt,
            utcNow,
            utcNow,
            confirmedBy,
            driverId);
    }

    public async Task<DeliverRepoResult> ConfirmDeliveryByUserAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        string actorId,
        ActorType actorType,
        string? notes,
        DateTimeOffset utcNow,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var booking = await _db.Bookings
            .FromSqlInterpolated($"SELECT * FROM bookings WHERE id = {bookingId} AND factory_id = {factoryId} FOR UPDATE")
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(ct);

        if (booking is null)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404), default, default, false, 0, default, default, null, null, null);
        }

        if (!isAdmin
            && booking.ProvisionedContextId.HasValue
            && callerProvisionedContextId.HasValue
            && booking.ProvisionedContextId.Value != callerProvisionedContextId.Value)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("UNAUTHORIZED_DELIVERY_CONFIRMER", "Only the authorized booking creator context may confirm delivery.", 403), booking.Status, booking.Status, false, 0, default, default, null, null, booking.AssignedDriverId);
        }

        if (!booking.PickupVerifiedAt.HasValue)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("PICKUP_NOT_VERIFIED", "Pickup OTP verification is required before delivery confirmation.", 409), booking.Status, booking.Status, false, 0, default, default, null, null, booking.AssignedDriverId);
        }

        if (booking.Status == BookingStatus.Completed)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_ALREADY_COMPLETED", "Booking delivery is already completed.", 409), booking.Status, booking.Status, false, 0, booking.ArrivedAtDestinationAt ?? utcNow, booking.DriverDeliverySubmittedAt ?? utcNow, booking.CompletedAt, null, booking.AssignedDriverId);
        }

        if (booking.Status != BookingStatus.ArrivedAtDestination)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("DELIVERY_NOT_READY_FOR_CONFIRMATION", $"Booking must be in ARRIVED_AT_DESTINATION state before employee confirmation (current: '{booking.Status}').", 409), booking.Status, booking.Status, false, 0, default, default, null, null, booking.AssignedDriverId);
        }

        var existingDeliveryVerif = await _db.DeliveryVerifications
            .IgnoreQueryFilters()
            .AnyAsync(v => v.BookingId == bookingId && v.VerificationStage == VerificationStage.Delivery, ct);
        if (existingDeliveryVerif)
        {
            await tx.RollbackAsync(ct);
            return new(false, new("BOOKING_ALREADY_COMPLETED", "Delivery verification record already exists.", 409), booking.Status, booking.Status, false, 0, booking.ArrivedAtDestinationAt ?? utcNow, booking.DriverDeliverySubmittedAt ?? utcNow, booking.CompletedAt, null, booking.AssignedDriverId);
        }

        var check = BookingStateMachine.ValidateTransition(BookingStatus.ArrivedAtDestination, BookingStatus.Completed, booking.PickupVerifiedAt, true);
        if (check.IsFailure)
        {
            await tx.RollbackAsync(ct);
            return new(false, check.Error, booking.Status, booking.Status, false, 0, default, default, null, null, booking.AssignedDriverId);
        }

        var dropLoc = await _db.BookingLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.BookingId == bookingId && l.Role == BookingLocationRole.Drop, ct);

        var prev = booking.Status;
        var confirmedBy = $"{actorType.ToSnakeUpper()}:{actorId}";
        booking.Status = BookingStatus.Completed;
        booking.DeliveryConfirmedAt = utcNow;
        booking.DriverDeliverySubmittedAt ??= utcNow;
        booking.CompletedAt = utcNow;
        booking.UpdatedAt = utcNow;

        _db.DeliveryVerifications.Add(new DeliveryVerification
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            VerificationStage = VerificationStage.Delivery,
            VerifiedByDriverId = booking.AssignedDriverId,
            ConfirmedByActor = confirmedBy,
            Latitude = dropLoc?.Latitude,
            Longitude = dropLoc?.Longitude,
            VerifiedAt = utcNow
        });

        _db.BookingStatusHistories.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = prev,
            NewStatus = BookingStatus.Completed,
            ActorType = actorType,
            ActorId = actorId,
            Reason = string.IsNullOrWhiteSpace(notes)
                ? "Delivery confirmed by employee User Portal"
                : $"Delivery confirmed by employee: {notes.Trim()}",
            OccurredAt = utcNow
        });

        await ReleaseBookingResourcesAsync(factoryId, booking, utcNow, ct);

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new(
            true,
            DomainError.None,
            prev,
            BookingStatus.Completed,
            false,
            0,
            booking.ArrivedAtDestinationAt ?? utcNow,
            booking.DriverDeliverySubmittedAt ?? utcNow,
            utcNow,
            confirmedBy,
            booking.AssignedDriverId);
    }

    private async Task ReleaseBookingResourcesAsync(
        Guid factoryId,
        Booking booking,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        if (booking.AssignedDriverId.HasValue)
        {
            var da = await _db.DriverAvailabilities
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(d => d.FactoryId == factoryId && d.DriverId == booking.AssignedDriverId.Value, ct);
            if (da is not null && da.CurrentBookingId == booking.Id)
            {
                da.CurrentBookingId = null;
                da.Status = da.IsOnline ? DriverAvailabilityStatus.Available : DriverAvailabilityStatus.Offline;
                da.UpdatedAt = utcNow;
            }
        }

        if (booking.AllocatedMheAssetId.HasValue)
        {
            var asset = await _db.MheAssets
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.FactoryId == factoryId && a.Id == booking.AllocatedMheAssetId.Value, ct);
            if (asset is not null && asset.CurrentBookingId == booking.Id)
            {
                asset.CurrentBookingId = null;
                asset.AvailabilityStatus = asset.OperationalStatus == MheOperationalStatus.Operational
                    ? MheAvailabilityStatus.Available
                    : MheAvailabilityStatus.Unavailable;
                asset.UpdatedAt = utcNow;
            }
        }

        var activeAssignments = await _db.BookingAssignments
            .IgnoreQueryFilters()
            .Where(a => a.FactoryId == factoryId && a.BookingId == booking.Id && a.AssignmentStatus == AssignmentStatus.Active)
            .ToListAsync(ct);
        foreach (var assign in activeAssignments)
        {
            assign.AssignmentStatus = AssignmentStatus.Completed;
            assign.ReleasedAt = utcNow;
        }

        var activeSessions = await _db.TrackingSessions
            .IgnoreQueryFilters()
            .Where(s => s.FactoryId == factoryId && s.BookingId == booking.Id && s.SessionStatus == TrackingSessionStatus.Active)
            .ToListAsync(ct);
        foreach (var sess in activeSessions)
        {
            sess.SessionStatus = TrackingSessionStatus.Closed;
            sess.EndedAt = utcNow;
        }

        var activeRoutes = await _db.Routes
            .IgnoreQueryFilters()
            .Where(r => r.FactoryId == factoryId && r.BookingId == booking.Id && r.IsActive)
            .ToListAsync(ct);
        foreach (var route in activeRoutes)
        {
            route.IsActive = false;
            route.RouteStatus = "COMPLETED";
        }
    }
}
