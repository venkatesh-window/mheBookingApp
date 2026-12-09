using System.Text.RegularExpressions;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Notifications;
using MHE.Application.Modules.Routing;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.StateMachine;

namespace MHE.Application.Modules.Verification;

public sealed record StartPickupRouteResult(
    bool Succeeded,
    DomainError Error,
    BookingStatus PreviousStatus,
    BookingStatus NewStatus,
    bool StateChanged);

public sealed record ArriveAtPickupResult(
    bool Succeeded,
    DomainError Error,
    BookingStatus PreviousStatus,
    double DistanceToPickupMeters,
    DateTimeOffset ArrivedAtPickupAtUtc,
    Guid OtpId,
    string? GeneratedPlaintextOtp,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CooldownUntilUtc,
    int MaxAttempts,
    int GenerationSequence,
    Guid? OwnerProvisionedContextId);

public sealed record ResendOtpResult(
    bool Succeeded,
    DomainError Error,
    Guid OtpId,
    string? GeneratedPlaintextOtp,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset CooldownUntilUtc,
    int MaxAttempts,
    int GenerationSequence,
    Guid? AssignedDriverId,
    Guid? OwnerProvisionedContextId);

public sealed record VerifyOtpRepoResult(
    bool Succeeded,
    DomainError Error,
    bool IsInvalidOtpFailure,
    int AttemptsUsed,
    int MaxAttempts,
    bool IsLocked,
    DateTimeOffset? LockedUntilUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? CooldownUntilUtc,
    DateTimeOffset? PickupVerifiedAtUtc,
    double? PickupLat,
    double? PickupLon);

public sealed record ArriveDestinationRepoResult(
    bool Succeeded,
    DomainError Error,
    BookingStatus PreviousStatus,
    double DistanceToDropMeters,
    DateTimeOffset ArrivedAtDestinationAtUtc,
    bool StateChanged);

public sealed record DeliverRepoResult(
    bool Succeeded,
    DomainError Error,
    BookingStatus PreviousStatus,
    BookingStatus NewStatus,
    bool AwaitingEmployeeConfirmation,
    double DistanceToDropMeters,
    DateTimeOffset ArrivedAtDestinationAtUtc,
    DateTimeOffset DriverSubmittedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? ConfirmedByActor,
    Guid? DriverId);

public interface IVerificationRepository
{
    Task<StartPickupRouteResult> StartPickupRouteAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<ArriveAtPickupResult> ArriveAtPickupAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DriverArrivalRequestDto request,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<DeliveryOtp?> GetLatestOtpForBookingAsync(
        Guid factoryId,
        Guid bookingId,
        CancellationToken ct = default);

    Task<ResendOtpResult> ResendPickupOtpAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<VerifyOtpRepoResult> VerifyPickupOtpAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        VerifyPickupOtpRequestDto request,
        FactoryDispatchConfig config,
        IOtpCryptoService crypto,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<ArriveDestinationRepoResult> ArriveAtDestinationAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DriverArrivalRequestDto request,
        FactoryDispatchConfig config,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<DeliverRepoResult> CompleteDeliveryByDriverAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        CompleteDeliveryRequestDto request,
        FactoryDispatchConfig config,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<DeliverRepoResult> ConfirmDeliveryByUserAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        string actorId,
        ActorType actorType,
        string? notes,
        DateTimeOffset utcNow,
        CancellationToken ct = default);
}

public sealed partial class PickupAndDeliveryService
{
    private readonly IVerificationRepository _repo;
    private readonly IBookingRepository _bookings;
    private readonly IFactoryRepository _factories;
    private readonly BookingRoutingService _bookingRouting;
    private readonly IOtpCryptoService _otpCrypto;
    private readonly IOtpDisplayVault _otpVault;
    private readonly IRealtimeNotifier _notifier;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly IOperationalAlertService? _alertService;

    public PickupAndDeliveryService(
        IVerificationRepository repo,
        IBookingRepository bookings,
        IFactoryRepository factories,
        BookingRoutingService bookingRouting,
        IOtpCryptoService otpCrypto,
        IOtpDisplayVault otpVault,
        IRealtimeNotifier notifier,
        ICurrentFactoryContext context,
        IClock clock,
        IAuditLogger audit,
        IOperationalAlertService? alertService = null)
    {
        _repo = repo;
        _bookings = bookings;
        _factories = factories;
        _bookingRouting = bookingRouting;
        _otpCrypto = otpCrypto;
        _otpVault = otpVault;
        _notifier = notifier;
        _context = context;
        _clock = clock;
        _audit = audit;
        _alertService = alertService;
    }

    public async Task<BookingResponseDto> StartPickupRouteAsync(
        Guid bookingId,
        StartPickupRouteRequestDto? request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var res = await _repo.StartPickupRouteAtomicallyAsync(factoryId, driverId, bookingId, now, ct);
        if (!res.Succeeded)
            throw new AppDomainException(res.Error);

        if (res.StateChanged)
        {
            await _notifier.NotifyBookingStatusChangedAsync(
                factoryId,
                bookingId,
                driverId,
                res.PreviousStatus,
                res.NewStatus,
                now,
                "Driver started route to pickup location",
                ct);

            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "PICKUP_ROUTE_STARTED",
                "Booking",
                bookingId.ToString(),
                ct: ct);
        }

        var booking = await _bookings.GetBookingByIdAsync(factoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found.", 404);
        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct);
        return BookingMapper.ToDriverSafeDto(booking, factory?.DispatchConfig);
    }

    public async Task<ArriveAtPickupResponseDto> ArriveAtPickupAsync(
        Guid bookingId,
        DriverArrivalRequestDto request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        ValidateArrivalGps(request, config, now);

        var res = await _repo.ArriveAtPickupAtomicallyAsync(factoryId, driverId, bookingId, request, config, _otpCrypto, now, ct);
        if (!res.Succeeded)
        {
            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "PICKUP_ARRIVAL_REJECTED",
                "Booking",
                bookingId.ToString(),
                outcome: "REJECTED",
                metadata: new { res.Error.Code },
                ct: ct);
            throw new AppDomainException(res.Error);
        }

        _otpVault.PurgeBookingOtps(factoryId, bookingId);
        if (!string.IsNullOrEmpty(res.GeneratedPlaintextOtp))
        {
            _otpVault.StoreForUser(
                factoryId,
                bookingId,
                res.OwnerProvisionedContextId,
                res.OtpId,
                res.GeneratedPlaintextOtp,
                res.ExpiresAtUtc);
        }

        await _audit.LogAsync(
            factoryId,
            ActorType.DriverPortal,
            driverId.ToString(),
            "PICKUP_OTP_GENERATED",
            "Booking",
            bookingId.ToString(),
            metadata: new
            {
                otpId = res.OtpId,
                sequence = res.GenerationSequence,
                distanceToPickupMeters = Math.Round(res.DistanceToPickupMeters, 2),
                expiresAtUtc = res.ExpiresAtUtc
            },
            ct: ct);

        if (!string.IsNullOrEmpty(res.GeneratedPlaintextOtp))
        {
            await _notifier.NotifyPickupOtpGeneratedAsync(
                factoryId,
                bookingId,
                new PickupOtpGeneratedEventDto(
                    bookingId,
                    res.OtpId,
                    res.GeneratedPlaintextOtp,
                    res.ExpiresAtUtc,
                    res.CooldownUntilUtc,
                    config.OtpTtlSeconds,
                    config.OtpResendCooldownSeconds,
                    res.GenerationSequence),
                ct);
        }

        await _notifier.NotifyPickupVerificationStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            new PickupVerificationStatusChangedDto(
                bookingId,
                BookingStatus.OtpPending.ToSnakeUpper(),
                true,
                res.ExpiresAtUtc,
                res.CooldownUntilUtc,
                0,
                res.MaxAttempts,
                res.MaxAttempts,
                false,
                null,
                null,
                now),
            ct);

        await _notifier.NotifyBookingStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            res.PreviousStatus,
            BookingStatus.OtpPending,
            now,
            "Driver arrived at pickup location; pickup OTP pending verification",
            ct);

        return new ArriveAtPickupResponseDto(
            bookingId,
            BookingStatus.OtpPending.ToSnakeUpper(),
            Math.Round(res.DistanceToPickupMeters, 2),
            res.ArrivedAtPickupAtUtc,
            res.ExpiresAtUtc,
            res.CooldownUntilUtc,
            res.MaxAttempts,
            res.MaxAttempts);
    }

    public async Task<UserPickupOtpResponseDto> GetPickupOtpForUserAsync(Guid bookingId, CancellationToken ct = default)
    {
        EnsureUserOrAdminContextForOtp(out var factoryId, out var isAdmin);
        var now = _clock.UtcNow;

        var booking = await _bookings.GetBookingByIdAsync(factoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        EnsureUserOwnsBooking(booking, isAdmin);

        var latestOtp = await _repo.GetLatestOtpForBookingAsync(factoryId, bookingId, ct);
        if (latestOtp is null)
        {
            return new UserPickupOtpResponseDto(
                booking.Id,
                booking.Status.ToSnakeUpper(),
                false,
                null,
                null,
                null,
                0,
                0,
                false,
                0,
                0,
                false,
                null);
        }

        var isPending = booking.Status == BookingStatus.OtpPending
            && latestOtp.ConsumedAt is null
            && latestOtp.SupersededAt is null;

        var isExpired = latestOtp.ExpiresAt <= now;
        var isLocked = latestOtp.IsLocked || (latestOtp.LockedUntil.HasValue && latestOtp.LockedUntil.Value > now);
        var cooldownRemaining = latestOtp.CooldownUntil.HasValue && latestOtp.CooldownUntil.Value > now
            ? (int)Math.Ceiling((latestOtp.CooldownUntil.Value - now).TotalSeconds)
            : 0;
        var remainingSeconds = isPending && !isExpired
            ? Math.Max(0, (int)Math.Ceiling((latestOtp.ExpiresAt - now).TotalSeconds))
            : 0;

        string? otpPlain = null;
        if (isPending && !isExpired && !isLocked)
        {
            otpPlain = _otpVault.TryGetForUser(
                factoryId,
                bookingId,
                latestOtp.Id,
                _context.ProvisionedContextId,
                isAdmin,
                now);
        }

        var canResend = booking.Status == BookingStatus.OtpPending
            && booking.PickupVerifiedAt is null
            && cooldownRemaining == 0;

        return new UserPickupOtpResponseDto(
            booking.Id,
            booking.Status.ToSnakeUpper(),
            otpPlain is not null,
            otpPlain,
            latestOtp.Id,
            latestOtp.ExpiresAt,
            remainingSeconds,
            cooldownRemaining,
            canResend,
            latestOtp.AttemptCount,
            latestOtp.MaxAttempts,
            isLocked,
            latestOtp.LockedUntil);
    }

    public async Task<UserPickupOtpResponseDto> ResendPickupOtpAsync(Guid bookingId, CancellationToken ct = default)
    {
        EnsureUserOrAdminContextForOtp(out var factoryId, out var isAdmin);
        var now = _clock.UtcNow;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        var res = await _repo.ResendPickupOtpAtomicallyAsync(
            factoryId,
            bookingId,
            _context.ProvisionedContextId,
            isAdmin,
            config,
            _otpCrypto,
            now,
            ct);

        if (!res.Succeeded)
            throw new AppDomainException(res.Error);

        _otpVault.PurgeBookingOtps(factoryId, bookingId);
        if (!string.IsNullOrEmpty(res.GeneratedPlaintextOtp))
        {
            _otpVault.StoreForUser(
                factoryId,
                bookingId,
                res.OwnerProvisionedContextId,
                res.OtpId,
                res.GeneratedPlaintextOtp,
                res.ExpiresAtUtc);
        }

        var actorType = isAdmin ? ActorType.FactoryAdmin : ActorType.UserPortal;
        var actorId = _context.DeviceOrStationCode ?? _context.ProvisionedContextId?.ToString() ?? "USER_PORTAL";
        await _audit.LogAsync(
            factoryId,
            actorType,
            actorId,
            "PICKUP_OTP_RESENT",
            "Booking",
            bookingId.ToString(),
            metadata: new
            {
                otpId = res.OtpId,
                sequence = res.GenerationSequence,
                expiresAtUtc = res.ExpiresAtUtc
            },
            ct: ct);

        if (!string.IsNullOrEmpty(res.GeneratedPlaintextOtp))
        {
            await _notifier.NotifyPickupOtpGeneratedAsync(
                factoryId,
                bookingId,
                new PickupOtpGeneratedEventDto(
                    bookingId,
                    res.OtpId,
                    res.GeneratedPlaintextOtp,
                    res.ExpiresAtUtc,
                    res.CooldownUntilUtc,
                    config.OtpTtlSeconds,
                    config.OtpResendCooldownSeconds,
                    res.GenerationSequence),
                ct);
        }

        await _notifier.NotifyPickupVerificationStatusChangedAsync(
            factoryId,
            bookingId,
            res.AssignedDriverId,
            new PickupVerificationStatusChangedDto(
                bookingId,
                BookingStatus.OtpPending.ToSnakeUpper(),
                true,
                res.ExpiresAtUtc,
                res.CooldownUntilUtc,
                0,
                res.MaxAttempts,
                res.MaxAttempts,
                false,
                null,
                null,
                now),
            ct);

        return new UserPickupOtpResponseDto(
            bookingId,
            BookingStatus.OtpPending.ToSnakeUpper(),
            !string.IsNullOrEmpty(res.GeneratedPlaintextOtp),
            res.GeneratedPlaintextOtp,
            res.OtpId,
            res.ExpiresAtUtc,
            config.OtpTtlSeconds,
            config.OtpResendCooldownSeconds,
            false,
            0,
            res.MaxAttempts,
            false,
            null);
    }

    public async Task<VerifyPickupOtpResponseDto> VerifyPickupOtpAsync(
        Guid bookingId,
        VerifyPickupOtpRequestDto request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var trimmed = request.OtpCode?.Trim() ?? string.Empty;
        if (!SixDigitRegex().IsMatch(trimmed))
            throw new AppDomainException("INVALID_OTP_FORMAT", "Pickup OTP must be a 6-digit numeric code.", 400);

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        var sanitizedReq = request with { OtpCode = trimmed };
        var res = await _repo.VerifyPickupOtpAtomicallyAsync(factoryId, driverId, bookingId, sanitizedReq, config, _otpCrypto, now, ct);

        if (!res.Succeeded)
        {
            if (res.IsInvalidOtpFailure)
            {
                if (res.IsLocked)
                    _otpVault.PurgeBookingOtps(factoryId, bookingId);

                await _audit.LogAsync(
                    factoryId,
                    ActorType.DriverPortal,
                    driverId.ToString(),
                    "PICKUP_OTP_VERIFY_FAILED",
                    "Booking",
                    bookingId.ToString(),
                    outcome: res.IsLocked ? "LOCKED" : "INVALID_OTP",
                    metadata: new
                    {
                        attemptsUsed = res.AttemptsUsed,
                        maxAttempts = res.MaxAttempts,
                        isLocked = res.IsLocked,
                        lockedUntilUtc = res.LockedUntilUtc
                    },
                    ct: ct);

                await _notifier.NotifyPickupVerificationStatusChangedAsync(
                    factoryId,
                    bookingId,
                    driverId,
                    new PickupVerificationStatusChangedDto(
                        bookingId,
                        BookingStatus.OtpPending.ToSnakeUpper(),
                        true,
                        res.ExpiresAtUtc,
                        res.CooldownUntilUtc,
                        res.AttemptsUsed,
                        Math.Max(0, res.MaxAttempts - res.AttemptsUsed),
                        res.MaxAttempts,
                        res.IsLocked,
                        res.LockedUntilUtc,
                        null,
                        now),
                    ct);

                if (res.IsLocked)
                {
                    MheMetrics.PickupOtpLockouts.Add(1);
                    if (_alertService is not null)
                    {
                        await _alertService.RaiseOrIncrementAsync(
                            factoryId,
                            OperationalAlertType.OtpLockout,
                            AlertSeverity.Critical,
                            $"OTPLOCK:{bookingId}",
                            "Pickup OTP Locked After Max Failed Attempts",
                            $"Booking {bookingId} OTP locked for driver {driverId} after {res.AttemptsUsed} failed attempts.",
                            bookingId,
                            driverId,
                            null,
                            null,
                            new { res.AttemptsUsed, res.MaxAttempts },
                            ct);
                    }
                }
            }
            else
            {
                await _audit.LogAsync(
                    factoryId,
                    ActorType.DriverPortal,
                    driverId.ToString(),
                    "PICKUP_OTP_VERIFY_REJECTED",
                    "Booking",
                    bookingId.ToString(),
                    outcome: "REJECTED",
                    metadata: new { res.Error.Code },
                    ct: ct);
            }

            throw new AppDomainException(res.Error);
        }

        // Purge plaintext OTP from transient cache immediately after consumption
        _otpVault.PurgeBookingOtps(factoryId, bookingId);

        var verifiedAt = res.PickupVerifiedAtUtc ?? now;

        // Calculate and activate A* route for LEG_TO_DESTINATION (Pickup/Current -> Drop)
        RouteDetailsDto? destRoute = null;
        var routeState = "ACTIVE";
        try
        {
            destRoute = await _bookingRouting.CalculateOrRecalculateAsync(
                bookingId,
                new CalculateRouteRequestDto(
                    LegType: RouteLegType.LegToDestination.ToSnakeUpper(),
                    OriginLatitude: request.Latitude ?? res.PickupLat,
                    OriginLongitude: request.Longitude ?? res.PickupLon),
                isRecalculation: false,
                triggerReason: "PICKUP_VERIFIED",
                ct);
        }
        catch (AppDomainException ex) when (ex.Error.Code is "NO_VALID_ROUTE" or "DRIVER_LOCATION_UNAVAILABLE" or "BOOKING_LOCATIONS_MISSING")
        {
            routeState = ex.Error.Code;
        }

        await _audit.LogAsync(
            factoryId,
            ActorType.DriverPortal,
            driverId.ToString(),
            "PICKUP_OTP_VERIFIED",
            "Booking",
            bookingId.ToString(),
            metadata: new
            {
                pickupVerifiedAtUtc = verifiedAt,
                routeState,
                destinationRouteId = destRoute?.RouteId
            },
            ct: ct);

        await _notifier.NotifyPickupVerificationStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            new PickupVerificationStatusChangedDto(
                bookingId,
                BookingStatus.EnRouteToDestination.ToSnakeUpper(),
                false,
                null,
                null,
                res.AttemptsUsed,
                0,
                res.MaxAttempts,
                false,
                null,
                verifiedAt,
                now),
            ct);

        await _notifier.NotifyPickupVerifiedAsync(
            factoryId,
            bookingId,
            driverId,
            new PickupVerifiedEventDto(
                bookingId,
                driverId,
                verifiedAt,
                BookingStatus.EnRouteToDestination.ToSnakeUpper()),
            ct);

        if (destRoute is not null)
        {
            await _notifier.NotifyDestinationRouteAvailableAsync(factoryId, bookingId, driverId, destRoute, ct);
        }

        await _notifier.NotifyBookingStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            BookingStatus.OtpPending,
            BookingStatus.PickupVerified,
            verifiedAt,
            "Pickup OTP verified successfully",
            ct);

        await _notifier.NotifyBookingStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            BookingStatus.PickupVerified,
            BookingStatus.EnRouteToDestination,
            now,
            "Navigated to destination leg after pickup verification",
            ct);

        return new VerifyPickupOtpResponseDto(
            bookingId,
            BookingStatus.EnRouteToDestination.ToSnakeUpper(),
            verifiedAt,
            destRoute,
            routeState);
    }

    public async Task<ArriveAtDestinationResponseDto> ArriveAtDestinationAsync(
        Guid bookingId,
        DriverArrivalRequestDto request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        ValidateArrivalGps(request, config, now);

        var res = await _repo.ArriveAtDestinationAtomicallyAsync(factoryId, driverId, bookingId, request, config, now, ct);
        if (!res.Succeeded)
            throw new AppDomainException(res.Error);

        if (res.StateChanged)
        {
            await _notifier.NotifyBookingStatusChangedAsync(
                factoryId,
                bookingId,
                driverId,
                res.PreviousStatus,
                BookingStatus.ArrivedAtDestination,
                now,
                "Driver arrived within destination geofence",
                ct);

            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "DESTINATION_ARRIVED",
                "Booking",
                bookingId.ToString(),
                metadata: new { distanceToDropMeters = Math.Round(res.DistanceToDropMeters, 2) },
                ct: ct);
        }

        return new ArriveAtDestinationResponseDto(
            bookingId,
            BookingStatus.ArrivedAtDestination.ToSnakeUpper(),
            Math.Round(res.DistanceToDropMeters, 2),
            res.ArrivedAtDestinationAtUtc,
            config.RequireEmployeeDeliveryConfirmation);
    }

    public async Task<DeliveryCompletionResponseDto> CompleteDeliveryByDriverAsync(
        Guid bookingId,
        CompleteDeliveryRequestDto request,
        CancellationToken ct = default)
    {
        EnsureDriverContext(out var factoryId, out var driverId);
        var now = _clock.UtcNow;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        ValidateArrivalGps(
            new DriverArrivalRequestDto(
                request.Latitude,
                request.Longitude,
                request.AccuracyMeters,
                request.ClientTimestampUtc,
                request.MheAssetId),
            config,
            now);

        var res = await _repo.CompleteDeliveryByDriverAtomicallyAsync(factoryId, driverId, bookingId, request, config, now, ct);
        if (!res.Succeeded)
        {
            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "DELIVERY_SUBMIT_REJECTED",
                "Booking",
                bookingId.ToString(),
                outcome: "REJECTED",
                metadata: new { res.Error.Code },
                ct: ct);
            throw new AppDomainException(res.Error);
        }

        if (res.AwaitingEmployeeConfirmation)
        {
            if (res.PreviousStatus != BookingStatus.ArrivedAtDestination)
            {
                await _notifier.NotifyBookingStatusChangedAsync(
                    factoryId,
                    bookingId,
                    driverId,
                    res.PreviousStatus,
                    BookingStatus.ArrivedAtDestination,
                    now,
                    "Driver submitted delivery; awaiting employee confirmation",
                    ct);
            }

            await _notifier.NotifyDeliveryCompletionPendingAsync(
                factoryId,
                bookingId,
                driverId,
                new DeliveryCompletionPendingEventDto(
                    bookingId,
                    driverId,
                    res.ArrivedAtDestinationAtUtc,
                    res.DriverSubmittedAtUtc,
                    "Driver arrived at drop zone and awaits employee confirmation."),
                ct);

            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "DELIVERY_COMPLETION_PENDING_USER",
                "Booking",
                bookingId.ToString(),
                metadata: new { distanceToDropMeters = Math.Round(res.DistanceToDropMeters, 2) },
                ct: ct);
        }
        else
        {
            var completedAt = res.CompletedAtUtc ?? now;
            await _notifier.NotifyDeliveryCompletedAsync(
                factoryId,
                bookingId,
                driverId,
                new DeliveryCompletedEventDto(
                    bookingId,
                    driverId,
                    res.ConfirmedByActor ?? $"DRIVER:{driverId}",
                    completedAt),
                ct);

            await _notifier.NotifyBookingStatusChangedAsync(
                factoryId,
                bookingId,
                driverId,
                res.PreviousStatus,
                BookingStatus.Completed,
                completedAt,
                "Delivery completed and MHE/driver released",
                ct);

            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "BOOKING_DELIVERY_COMPLETED",
                "Booking",
                bookingId.ToString(),
                metadata: new
                {
                    confirmedBy = res.ConfirmedByActor,
                    distanceToDropMeters = Math.Round(res.DistanceToDropMeters, 2)
                },
                ct: ct);
            MheMetrics.BookingsCompleted.Add(1);
        }

        return new DeliveryCompletionResponseDto(
            bookingId,
            res.NewStatus.ToSnakeUpper(),
            res.AwaitingEmployeeConfirmation,
            res.ArrivedAtDestinationAtUtc,
            res.DriverSubmittedAtUtc,
            res.CompletedAtUtc,
            res.ConfirmedByActor,
            Math.Round(res.DistanceToDropMeters, 2));
    }

    public async Task<DeliveryCompletionResponseDto> ConfirmDeliveryByUserAsync(
        Guid bookingId,
        ConfirmDeliveryRequestDto? request,
        CancellationToken ct = default)
    {
        EnsureUserOrAdminContextForOtp(out var factoryId, out var isAdmin);
        var now = _clock.UtcNow;

        var actorType = isAdmin ? ActorType.FactoryAdmin : ActorType.UserPortal;
        var actorId = _context.DeviceOrStationCode ?? _context.ProvisionedContextId?.ToString() ?? "USER_PORTAL";

        var res = await _repo.ConfirmDeliveryByUserAtomicallyAsync(
            factoryId,
            bookingId,
            _context.ProvisionedContextId,
            isAdmin,
            actorId,
            actorType,
            request?.ConfirmationNotes,
            now,
            ct);

        if (!res.Succeeded)
            throw new AppDomainException(res.Error);

        var completedAt = res.CompletedAtUtc ?? now;
        var driverId = res.DriverId ?? Guid.Empty;

        await _notifier.NotifyDeliveryCompletedAsync(
            factoryId,
            bookingId,
            res.DriverId,
            new DeliveryCompletedEventDto(
                bookingId,
                driverId,
                res.ConfirmedByActor ?? $"{actorType.ToSnakeUpper()}:{actorId}",
                completedAt),
            ct);

        await _notifier.NotifyBookingStatusChangedAsync(
            factoryId,
            bookingId,
            res.DriverId,
            res.PreviousStatus,
            BookingStatus.Completed,
            completedAt,
            request?.ConfirmationNotes ?? "Delivery confirmed by employee",
            ct);

        await _audit.LogAsync(
            factoryId,
            actorType,
            actorId,
            "BOOKING_DELIVERY_CONFIRMED_BY_EMPLOYEE",
            "Booking",
            bookingId.ToString(),
            metadata: new { confirmedBy = res.ConfirmedByActor },
            ct: ct);
        MheMetrics.BookingsCompleted.Add(1);

        return new DeliveryCompletionResponseDto(
            bookingId,
            BookingStatus.Completed.ToSnakeUpper(),
            false,
            res.ArrivedAtDestinationAtUtc,
            res.DriverSubmittedAtUtc,
            completedAt,
            res.ConfirmedByActor,
            null);
    }

    private void EnsureDriverContext(out Guid factoryId, out Guid driverId)
    {
        if (!_context.HasFactoryScope || _context.ContextType != ContextType.DriverPortal || _context.DriverId is null)
            throw new AppDomainException("DRIVER_CONTEXT_REQUIRED", "An authorized driver device context is required.", 403);

        factoryId = _context.FactoryId;
        driverId = _context.DriverId.Value;
    }

    private void EnsureUserOrAdminContextForOtp(out Guid factoryId, out bool isAdmin)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        if (_context.ContextType == ContextType.DriverPortal)
            throw new AppDomainException("OTP_ACCESS_FORBIDDEN_FOR_DRIVER", "Driver contexts cannot view or resend user pickup OTPs or confirm employee delivery.", 403);

        factoryId = _context.FactoryId;
        isAdmin = _context.ContextType == ContextType.FactoryAdmin;
    }

    private void EnsureUserOwnsBooking(Booking booking, bool isAdmin)
    {
        if (!isAdmin
            && booking.ProvisionedContextId.HasValue
            && _context.ProvisionedContextId.HasValue
            && booking.ProvisionedContextId.Value != _context.ProvisionedContextId.Value)
        {
            throw new AppDomainException("UNAUTHORIZED_OTP_REQUESTER", "Only the authorized booking creator context may access this booking's OTP.", 403);
        }
    }

    private static void ValidateArrivalGps(DriverArrivalRequestDto request, FactoryDispatchConfig config, DateTimeOffset utcNow)
    {
        if (!GeoMath.IsValidCoordinate(request.Latitude, request.Longitude))
            throw new AppDomainException("INVALID_ARRIVAL_GPS", "Arrival GPS latitude or longitude is invalid.", 422);

        if (!double.IsFinite(request.AccuracyMeters) || request.AccuracyMeters < 0)
            throw new AppDomainException("INVALID_ARRIVAL_GPS", "GPS accuracy must be a non-negative finite number.", 422);

        if (request.AccuracyMeters > config.ArrivalMaxGpsAccuracyMeters)
        {
            throw new AppDomainException(
                "INACCURATE_ARRIVAL_GPS",
                $"GPS accuracy {request.AccuracyMeters:F1}m exceeds factory arrival limit of {config.ArrivalMaxGpsAccuracyMeters:F1}m.",
                422);
        }

        var clientTs = request.ClientTimestampUtc.ToUniversalTime();
        if (clientTs > utcNow.AddMinutes(2))
            throw new AppDomainException("INVALID_ARRIVAL_GPS", "Arrival GPS timestamp cannot be in the future.", 422);

        var ageSeconds = (utcNow - clientTs).TotalSeconds;
        if (ageSeconds > config.ArrivalMaxGpsAgeSeconds)
        {
            throw new AppDomainException(
                "STALE_ARRIVAL_GPS",
                $"Arrival GPS reading is {ageSeconds:F1}s old, exceeding factory freshness limit of {config.ArrivalMaxGpsAgeSeconds:F1}s.",
                422);
        }
    }

    [GeneratedRegex(@"^\d{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex SixDigitRegex();
}
