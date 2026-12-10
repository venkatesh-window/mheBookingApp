using System.Text.Json;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Mhe;
using MHE.Application.Modules.Notifications;
using MHE.Application.Modules.Verification;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.StateMachine;

namespace MHE.Application.Modules.Bookings;

public interface IBookingRepository
{
    Task<Booking?> GetBookingByIdAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default);
    Task<IReadOnlyList<Booking>> ListFactoryBookingsAsync(Guid factoryId, BookingStatus? status, int page, int pageSize, CancellationToken ct = default);
    Task<int> CountOverlappingBookingsForTypeAsync(
        Guid factoryId,
        Guid mheTypeId,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd,
        CancellationToken ct = default);
    Task<(int OperationalAssets, int QualifiedDrivers)> GetCapacityCountsForTypeAsync(
        Guid factoryId,
        Guid mheTypeId,
        DateTimeOffset targetTime,
        CancellationToken ct = default);
    Task AddBookingAsync(Booking booking, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
    Task<bool> CancelBookingAtomicallyAsync(
        Guid factoryId,
        Guid bookingId,
        ActorType actorType,
        string actorId,
        string reason,
        DateTimeOffset utcNow,
        CancellationToken ct = default);
    Task<bool> RetryBookingAsync(
        Guid factoryId,
        Guid bookingId,
        int initialRadiusMeters,
        int expansionIntervalSeconds,
        string actorId,
        DateTimeOffset utcNow,
        CancellationToken ct = default);
    Task AddDelayReportAsync(DelayReport report, CancellationToken ct = default);
    Task<IReadOnlyList<SearchingAvailableVehicleDto>> GetAvailableVehiclesNearBookingAsync(
        Guid factoryId,
        Guid bookingId,
        CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> GetSearchingBookingIdsAsync(Guid factoryId, CancellationToken ct = default);
}

public sealed class BookingService
{
    private readonly IBookingRepository _bookings;
    private readonly IFactoryRepository _factories;
    private readonly IMheRepository _mhe;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IDispatchWakeupSignal _wakeup;
    private readonly IRealtimeNotifier _notifier;
    private readonly IAuditLogger _audit;
    private readonly IOtpDisplayVault? _otpVault;
    private readonly IOperationalAlertService? _alertService;
    private readonly IEnterpriseNotificationDispatcher? _enterpriseNotifications;

    public BookingService(
        IBookingRepository bookings,
        IFactoryRepository factories,
        IMheRepository mhe,
        ICurrentFactoryContext context,
        IClock clock,
        IDispatchWakeupSignal wakeup,
        IRealtimeNotifier notifier,
        IAuditLogger audit,
        IOtpDisplayVault? otpVault = null,
        IOperationalAlertService? alertService = null,
        IEnterpriseNotificationDispatcher? enterpriseNotifications = null)
    {
        _bookings = bookings;
        _factories = factories;
        _mhe = mhe;
        _context = context;
        _clock = clock;
        _wakeup = wakeup;
        _notifier = notifier;
        _audit = audit;
        _otpVault = otpVault;
        _alertService = alertService;
        _enterpriseNotifications = enterpriseNotifications;
    }

    public async Task<BookingResponseDto> CreateBookingAsync(
        CreateBookingRequestDto request,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var factoryId = _context.FactoryId;
        var now = _clock.UtcNow;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factoryId };

        if (!Enum.TryParse<BookingType>(request.BookingType, ignoreCase: true, out var bookingType))
            throw new AppDomainException("INVALID_BOOKING_TYPE", $"Invalid booking type '{request.BookingType}'.", 400);

        if (request.EstimatedDurationMinutes is < 5 or > 480)
            throw new AppDomainException("INVALID_DURATION", "Estimated duration must be between 5 and 480 minutes.", 400);

        var mheType = await _mhe.GetMheTypeAsync(factoryId, request.MheTypeId, ct)
            ?? throw new AppDomainException("MHE_TYPE_NOT_FOUND", "Selected MHE category does not belong to this factory or is inactive.", 404);

        if (request.RequiredCapacityKg.HasValue && request.RequiredCapacityKg.Value > mheType.MaxCapacityKg)
            throw new AppDomainException("CAPACITY_EXCEEDS_MHE_TYPE", $"Requested capacity {request.RequiredCapacityKg}kg exceeds max {mheType.MaxCapacityKg}kg for {mheType.Name}.", 400);

        var pickup = await ResolveAndValidateEndpointAsync(factory, BookingLocationRole.Pickup, request.Pickup, ct);
        var drop = await ResolveAndValidateEndpointAsync(factory, BookingLocationRole.Drop, request.Drop, ct);

        if (GeoMath.HaversineMeters(pickup.Latitude, pickup.Longitude, drop.Latitude, drop.Longitude) < 1.0
            && string.Equals(pickup.Label, drop.Label, StringComparison.OrdinalIgnoreCase))
        {
            throw new AppDomainException("SAME_PICKUP_AND_DROP", "Pickup and drop locations must be distinct.", 400);
        }

        var isScheduled = bookingType == BookingType.Scheduled;
        DateTimeOffset? scheduledStart = null;
        DateTimeOffset? scheduledRelease = null;

        if (isScheduled)
        {
            if (!request.ScheduledStartAt.HasValue)
                throw new AppDomainException("SCHEDULED_TIME_REQUIRED", "ScheduledStartAt is required for scheduled bookings.", 400);

            scheduledStart = request.ScheduledStartAt.Value.ToUniversalTime();
            if (scheduledStart.Value <= now.AddMinutes(1))
                throw new AppDomainException("INVALID_SCHEDULED_TIME", "Scheduled start time must be in the future.", 400);

            if (scheduledStart.Value > now.AddDays(30))
                throw new AppDomainException("SCHEDULED_TOO_FAR", "Scheduled bookings cannot exceed 30 days ahead.", 400);

            var windowEnd = scheduledStart.Value.AddMinutes(request.EstimatedDurationMinutes);
            var (assetsCount, driversCount) = await _bookings.GetCapacityCountsForTypeAsync(factoryId, mheType.Id, scheduledStart.Value, ct);
            var overlapping = await _bookings.CountOverlappingBookingsForTypeAsync(factoryId, mheType.Id, scheduledStart.Value, windowEnd, ct);

            if (assetsCount <= 0 || driversCount <= 0)
                throw new AppDomainException("NO_FACTORY_CAPACITY", "No operational MHE units or qualified drivers are configured for this MHE type.", 409);

            if (overlapping >= Math.Min(assetsCount, driversCount))
                throw new AppDomainException("SCHEDULE_CONFLICT", "No compatible MHE or qualified driver capacity remains available for the requested time slot.", 409);

            var candidateRelease = scheduledStart.Value.AddMinutes(-config.ScheduledReleaseLeadMinutes);
            scheduledRelease = candidateRelease <= now ? now : candidateRelease;
        }
        else
        {
            var (assetsCount, driversCount) = await _bookings.GetCapacityCountsForTypeAsync(factoryId, mheType.Id, now, ct);
            if (assetsCount <= 0)
                throw new AppDomainException("NO_OPERATIONAL_MHE", "No operational MHE units of the selected category exist in this factory.", 409);
            if (driversCount <= 0)
                throw new AppDomainException("NO_QUALIFIED_DRIVERS", "No qualified active drivers exist for the selected MHE category.", 409);
        }

        var bookingId = Guid.NewGuid();
        var bookingRef = $"CAT-{now:yyyyMMdd}-{bookingId.ToString("N")[..6].ToUpperInvariant()}";

        var startSearchingImmediately = !isScheduled || scheduledRelease <= now;
        var initialStatus = startSearchingImmediately ? BookingStatus.SearchingForDriver : BookingStatus.Created;

        var booking = new Booking
        {
            Id = bookingId,
            BookingReference = bookingRef,
            FactoryId = factoryId,
            MheTypeId = mheType.Id,
            MheType = mheType,
            RequiredCapacityKg = request.RequiredCapacityKg,
            ProvisionedContextId = _context.ProvisionedContextId,
            RequestedStationLabel = string.IsNullOrWhiteSpace(request.RequestedStationLabel)
                ? (_context.DeviceOrStationCode ?? "USER_PORTAL")
                : request.RequestedStationLabel.Trim(),
            BookingType = bookingType,
            Status = initialStatus,
            IsScheduled = isScheduled,
            ScheduledStartAt = scheduledStart,
            EstimatedDurationMinutes = request.EstimatedDurationMinutes,
            ScheduledReleaseAt = scheduledRelease,
            DispatchAttemptNumber = 1,
            CurrentSearchRadiusMeters = startSearchingImmediately ? config.InitialRadiusMeters : 0,
            DispatchStartedAt = startSearchingImmediately ? now : null,
            NextRadiusExpansionAt = startSearchingImmediately ? now.AddSeconds(config.ExpansionIntervalSeconds) : null,
            Notes = request.Notes?.Trim(),
            CreatedAt = now,
            UpdatedAt = now
        };

        pickup.BookingId = bookingId;
        drop.BookingId = bookingId;
        booking.Locations.Add(pickup);
        booking.Locations.Add(drop);

        booking.StatusHistory.Add(new BookingStatusHistory
        {
            BookingId = bookingId,
            FactoryId = factoryId,
            PreviousStatus = null,
            NewStatus = BookingStatus.Created,
            ActorType = ActorType.UserPortal,
            ActorId = _context.DeviceOrStationCode ?? _context.ProvisionedContextId?.ToString() ?? "USER_PORTAL",
            Reason = isScheduled ? "Scheduled booking created" : "Immediate booking created",
            OccurredAt = now
        });

        if (startSearchingImmediately)
        {
            booking.StatusHistory.Add(new BookingStatusHistory
            {
                BookingId = bookingId,
                FactoryId = factoryId,
                PreviousStatus = BookingStatus.Created,
                NewStatus = BookingStatus.SearchingForDriver,
                ActorType = ActorType.SystemWorker,
                ActorId = "DISPATCH_ENGINE",
                Reason = $"Initial dispatch search started at {config.InitialRadiusMeters}m",
                OccurredAt = now
            });
        }

        await _bookings.AddBookingAsync(booking, ct);
        await _bookings.SaveChangesAsync(ct);
        MheMetrics.BookingsCreated.Add(1);

        await _audit.LogAsync(
            factoryId,
            ActorType.UserPortal,
            booking.RequestedStationLabel,
            "BOOKING_CREATED",
            "Booking",
            bookingId.ToString(),
            metadata: new { bookingRef, bookingType = bookingType.ToString(), initialStatus = initialStatus.ToString() },
            ct: ct);

        if (startSearchingImmediately)
        {
            await _wakeup.NotifyBookingQueuedAsync(bookingId, ct);
        }

        var reloaded = await _bookings.GetBookingByIdAsync(factoryId, bookingId, ct) ?? booking;
        if (_enterpriseNotifications is not null)
        {
            await _enterpriseNotifications.DispatchEventAsync(
                factoryId,
                bookingId,
                "BOOKING_CREATED",
                bookingRef,
                new Dictionary<string, string>
                {
                    ["station"] = booking.RequestedStationLabel,
                    ["mheType"] = mheType.Name
                },
                $"booking:{bookingId}:created",
                ct: ct);
        }
        return BookingMapper.ToUserSafeDto(reloaded, config);
    }

    public async Task<BookingResponseDto> GetBookingAsync(Guid bookingId, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        var factory = await _factories.GetFactoryWithConfigAsync(_context.FactoryId, ct);
        var config = factory?.DispatchConfig;

        if (_context.ContextType == ContextType.DriverPortal)
            return BookingMapper.ToDriverSafeDto(booking, config);

        string? otpPlain = null;
        if (_otpVault is not null && booking.Status == BookingStatus.OtpPending && booking.PickupVerifiedAt is null)
        {
            var activeOtp = booking.DeliveryOtps
                .Where(o => o.ConsumedAt == null && o.SupersededAt == null && !o.IsLocked && o.ExpiresAt > _clock.UtcNow)
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.GenerationSequence)
                .FirstOrDefault();
            if (activeOtp is not null)
            {
                otpPlain = _otpVault.TryGetForUser(
                    _context.FactoryId,
                    booking.Id,
                    activeOtp.Id,
                    _context.ProvisionedContextId,
                    _context.ContextType == ContextType.FactoryAdmin,
                    _clock.UtcNow);
            }
        }

        return BookingMapper.ToUserSafeDto(booking, config, otpPlain);
    }

    public async Task<IReadOnlyList<SearchingAvailableVehicleDto>> GetAvailableVehiclesAsync(
        Guid bookingId,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        return await _bookings.GetAvailableVehiclesNearBookingAsync(_context.FactoryId, booking.Id, ct);
    }

    public async Task<IReadOnlyList<BookingResponseDto>> ListBookingsAsync(
        string? status,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        BookingStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<BookingStatus>(status.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var s))
                throw new AppDomainException("INVALID_STATUS", $"Invalid booking status '{status}'.", 400);
            parsedStatus = s;
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var factory = await _factories.GetFactoryWithConfigAsync(_context.FactoryId, ct);
        var items = await _bookings.ListFactoryBookingsAsync(_context.FactoryId, parsedStatus, page, pageSize, ct);
        return items.Select(b => _context.ContextType == ContextType.DriverPortal
            ? BookingMapper.ToDriverSafeDto(b, factory?.DispatchConfig)
            : BookingMapper.ToUserSafeDto(b, factory?.DispatchConfig)).ToList();
    }

    public async Task<BookingResponseDto> CancelBookingAsync(Guid bookingId, CancelBookingRequestDto request, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        if (!BookingStateMachine.PrePickupCancellableStatuses.Contains(booking.Status))
            throw new AppDomainException("CANNOT_CANCEL_BOOKING", $"Booking in status '{booking.Status}' cannot be cancelled.", 409);

        var actorType = _context.ContextType == ContextType.FactoryAdmin ? ActorType.FactoryAdmin : ActorType.UserPortal;
        var actorId = _context.DeviceOrStationCode ?? _context.ProvisionedContextId?.ToString() ?? "USER_PORTAL";
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? "Cancelled by user" : request.Reason.Trim();
        var now = _clock.UtcNow;

        var previous = booking.Status;
        var cancelled = await _bookings.CancelBookingAtomicallyAsync(_context.FactoryId, bookingId, actorType, actorId, reason, now, ct);
        if (!cancelled)
            throw new AppDomainException("CANNOT_CANCEL_BOOKING", "Booking status changed concurrently and could not be cancelled.", 409);

        foreach (var pendingNotif in booking.DriverNotifications.Where(n => n.ResponseStatus == DriverNotificationResponseStatus.Pending))
        {
            await _notifier.NotifyBookingOfferClosedAsync(_context.FactoryId, pendingNotif.DriverId, new BookingOfferClosedDto(bookingId, "CANCELLED"), ct);
        }

        await _notifier.NotifyBookingStatusChangedAsync(
            _context.FactoryId,
            bookingId,
            booking.AssignedDriverId,
            previous,
            BookingStatus.Cancelled,
            now,
            reason,
            ct);

        await _audit.LogAsync(_context.FactoryId, actorType, actorId, "BOOKING_CANCELLED", "Booking", bookingId.ToString(), metadata: new { reason }, ct: ct);

        return await GetBookingAsync(bookingId, ct);
    }

    public async Task<BookingResponseDto> RetryBookingAsync(Guid bookingId, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var factory = await _factories.GetFactoryWithConfigAsync(_context.FactoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory not found.", 404);
        var config = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = _context.FactoryId };

        var actorId = _context.DeviceOrStationCode ?? _context.ProvisionedContextId?.ToString() ?? "USER_PORTAL";
        var now = _clock.UtcNow;

        var retried = await _bookings.RetryBookingAsync(
            _context.FactoryId,
            bookingId,
            config.InitialRadiusMeters,
            config.ExpansionIntervalSeconds,
            actorId,
            now,
            ct);

        if (!retried)
            throw new AppDomainException("CANNOT_RETRY_BOOKING", "Only DRIVER_NOT_FOUND or EXPIRED bookings can be retried.", 409);

        await _audit.LogAsync(_context.FactoryId, ActorType.UserPortal, actorId, "BOOKING_RETRIED", "Booking", bookingId.ToString(), ct: ct);
        await _wakeup.NotifyBookingQueuedAsync(bookingId, ct);

        return await GetBookingAsync(bookingId, ct);
    }

    public async Task ReportIssueAsync(
        Guid bookingId,
        DelayReportSource source,
        string categoryText,
        string description,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        if (!Enum.TryParse<DelayReportCategory>(categoryText.Replace("_", string.Empty, StringComparison.Ordinal), ignoreCase: true, out var category))
            throw new AppDomainException("INVALID_REPORT_CATEGORY", $"Invalid issue category '{categoryText}'.", 400);

        var actorId = _context.DriverId?.ToString() ?? _context.DeviceOrStationCode ?? "PORTAL";
        var report = new DelayReport
        {
            BookingId = booking.Id,
            FactoryId = _context.FactoryId,
            SourceType = source,
            ReporterActorId = actorId,
            Category = category,
            Description = string.IsNullOrWhiteSpace(description) ? category.ToString() : description.Trim(),
            DispatcherNotified = true,
            CreatedAt = _clock.UtcNow
        };

        await _bookings.AddDelayReportAsync(report, ct);
        await _bookings.SaveChangesAsync(ct);

        await _audit.LogAsync(_context.FactoryId,
            source == DelayReportSource.Driver ? ActorType.DriverPortal : ActorType.UserPortal,
            actorId,
            "BOOKING_ISSUE_REPORTED",
            "DelayReport",
            report.Id.ToString(),
            metadata: new { bookingId, category = category.ToString() },
            ct: ct);

        if (_alertService is not null)
        {
            await _alertService.RaiseOrIncrementAsync(
                _context.FactoryId,
                category is DelayReportCategory.RoadBlocked or DelayReportCategory.DestinationInaccessible
                    ? OperationalAlertType.RoadBlocked
                    : OperationalAlertType.TripDelay,
                category == DelayReportCategory.SafetyIssue ? AlertSeverity.Critical : AlertSeverity.Warning,
                $"REPORT:{bookingId}:{category}",
                $"Issue reported on {booking.BookingReference}: {category.ToSnakeUpper()}",
                report.Description,
                bookingId,
                booking.AssignedDriverId,
                booking.AllocatedMheAssetId,
                null,
                new { reportId = report.Id, source = source.ToSnakeUpper() },
                ct);
        }

        if (_enterpriseNotifications is not null)
        {
            await _enterpriseNotifications.DispatchEventAsync(
                _context.FactoryId,
                bookingId,
                "BOOKING_ISSUE_REPORTED",
                booking.BookingReference,
                new Dictionary<string, string>
                {
                    ["summary"] = $"{category.ToSnakeUpper()}: {report.Description}"
                },
                $"booking:{bookingId}:issue:{report.Id}",
                ct: ct);
        }
    }

    private async Task<BookingLocation> ResolveAndValidateEndpointAsync(
        Factory factory,
        BookingLocationRole role,
        BookingLocationInputDto input,
        CancellationToken ct)
    {
        double lat = input.Latitude;
        double lon = input.Longitude;
        string label = input.Label?.Trim() ?? string.Empty;
        Guid? factoryLocationId = input.FactoryLocationId;

        if (factoryLocationId.HasValue)
        {
            var loc = await _factories.GetLocationByIdAsync(factory.Id, factoryLocationId.Value, ct)
                ?? throw new AppDomainException("LOCATION_NOT_FOUND", $"{role} location does not exist in your authorized factory.", 404);

            if (role == BookingLocationRole.Pickup && !loc.IsPickupAllowed)
                throw new AppDomainException("PICKUP_NOT_ALLOWED", $"Location '{loc.Name}' is not permitted for pickup.", 400);
            if (role == BookingLocationRole.Drop && !loc.IsDropAllowed)
                throw new AppDomainException("DROP_NOT_ALLOWED", $"Location '{loc.Name}' is not permitted for drop.", 400);

            lat = loc.Latitude;
            lon = loc.Longitude;
            if (string.IsNullOrWhiteSpace(label))
                label = loc.Name;
        }
        else
        {
            if (string.IsNullOrWhiteSpace(label))
                throw new AppDomainException("LOCATION_LABEL_REQUIRED", $"{role} label is required when using custom coordinates.", 400);
            if (!GeoMath.IsValidCoordinate(lat, lon))
                throw new AppDomainException("INVALID_COORDINATES", $"{role} coordinates are invalid.", 400);
        }

        var distanceFromCenter = GeoMath.HaversineMeters(factory.CenterLatitude, factory.CenterLongitude, lat, lon);
        if (distanceFromCenter > factory.GeofenceRadiusMeters)
        {
            throw new AppDomainException(
                "LOCATION_OUTSIDE_FACTORY_GEOFENCE",
                $"{role} location '{label}' is {distanceFromCenter:F0}m from factory center, exceeding geofence radius {factory.GeofenceRadiusMeters:F0}m.",
                400);
        }

        return new BookingLocation
        {
            FactoryId = factory.Id,
            Role = role,
            FactoryLocationId = factoryLocationId,
            Label = label,
            Latitude = lat,
            Longitude = lon
        };
    }
}

public static class BookingMapper
{
    public static BookingResponseDto ToUserSafeDto(Booking b, FactoryDispatchConfig? config = null, string? otpForUser = null) =>
        MapInternal(b, config, includeOtpForUser: true, otpForUser);

    public static BookingResponseDto ToDriverSafeDto(Booking b, FactoryDispatchConfig? config = null) =>
        MapInternal(b, config, includeOtpForUser: false, otpForUser: null);

    private static BookingResponseDto MapInternal(
        Booking b,
        FactoryDispatchConfig? config,
        bool includeOtpForUser,
        string? otpForUser)
    {
        var pickupLoc = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
        var dropLoc = b.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);

        var pickupDto = pickupLoc is null
            ? new BookingLocationDto("PICKUP", null, string.Empty, 0, 0)
            : new BookingLocationDto("PICKUP", pickupLoc.FactoryLocationId, pickupLoc.Label, pickupLoc.Latitude, pickupLoc.Longitude);

        var dropDto = dropLoc is null
            ? new BookingLocationDto("DROP", null, string.Empty, 0, 0)
            : new BookingLocationDto("DROP", dropLoc.FactoryLocationId, dropLoc.Label, dropLoc.Latitude, dropLoc.Longitude);

        AllocatedMheSummaryDto? allocatedDto = b.AllocatedMheAsset is null
            ? null
            : new AllocatedMheSummaryDto(
                b.AllocatedMheAsset.Id,
                b.AllocatedMheAsset.AssetNumber,
                b.MheType.Code,
                b.MheType.Name,
                b.AllocatedMheAsset.CapacityKg);

        AssignedDriverSummaryDto? driverDto = b.AssignedDriver is null
            ? null
            : new AssignedDriverSummaryDto(
                b.AssignedDriver.Id,
                b.AssignedDriver.DriverCode,
                b.AssignedDriver.DisplayName,
                null,
                null,
                null);

        var activeRoute = b.Routes
            .Where(r => r.IsActive)
            .OrderByDescending(r => r.CalculatedAt)
            .ThenByDescending(r => r.RouteVersion)
            .FirstOrDefault();
        RouteSummaryDto? routeDto = activeRoute is null
            ? null
            : Routing.BookingRoutingService.ToSummaryDto(activeRoute);

        var activeOtp = includeOtpForUser && b.Status == BookingStatus.OtpPending
            ? b.DeliveryOtps
                .Where(o => o.ConsumedAt == null && o.SupersededAt == null)
                .OrderByDescending(o => o.CreatedAt)
                .ThenByDescending(o => o.GenerationSequence)
                .FirstOrDefault()
            : null;

        // OTP plaintext is NEVER stored in DB or surfaced to driver contexts.
        string? resolvedOtp = includeOtpForUser ? otpForUser : null;
        var awaitingEmployeeConfirm = b.Status == BookingStatus.ArrivedAtDestination
            && b.DriverDeliverySubmittedAt.HasValue
            && !b.DeliveryConfirmedAt.HasValue;

        return new BookingResponseDto(
            b.Id,
            b.BookingReference,
            b.FactoryId,
            b.Status.ToSnakeUpper(),
            b.BookingType.ToSnakeUpper(),
            b.IsScheduled,
            b.ScheduledStartAt,
            b.EstimatedDurationMinutes,
            b.ScheduledReleaseAt,
            b.MheTypeId,
            b.MheType.Code,
            b.MheType.Name,
            b.RequiredCapacityKg,
            b.RequestedStationLabel,
            b.DispatchAttemptNumber,
            b.CurrentSearchRadiusMeters,
            config?.MaxRadiusMeters ?? 1000,
            config?.ExpansionIntervalSeconds ?? 13,
            b.DispatchStartedAt,
            b.NextRadiusExpansionAt,
            b.DriverNotifications.Count(n => n.DispatchAttemptNumber == b.DispatchAttemptNumber),
            pickupDto,
            dropDto,
            allocatedDto,
            driverDto,
            routeDto,
            resolvedOtp,
            b.AcceptedAt,
            b.PickupVerifiedAt,
            b.CompletedAt,
            b.CreatedAt,
            b.StatusHistory
                .OrderBy(h => h.OccurredAt)
                .Select(h => new BookingStatusHistoryDto(
                    h.PreviousStatus?.ToSnakeUpper(),
                    h.NewStatus.ToSnakeUpper(),
                    h.ActorType.ToSnakeUpper(),
                    h.ActorId,
                    h.Reason,
                    h.OccurredAt))
                .ToList(),
            activeOtp?.ExpiresAt,
            activeOtp?.CooldownUntil,
            b.ArrivedAtPickupAt,
            b.ArrivedAtDestinationAt,
            b.DriverDeliverySubmittedAt,
            awaitingEmployeeConfirm);
    }
}
