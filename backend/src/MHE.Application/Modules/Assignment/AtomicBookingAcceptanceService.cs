using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Notifications;
using MHE.Application.Modules.Routing;
using MHE.Application.Modules.Tracking;
using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Assignment;

public sealed record AtomicAcceptOutcome(
    bool Succeeded,
    DomainError Error,
    BookingResponseDto? BookingDto,
    AcceptBookingResponseDto? DriverAcceptDto,
    IReadOnlyList<Guid> LosingDriverIds);

public interface IAtomicBookingAcceptanceRepository
{
    Task<AtomicAcceptOutcome> TryAcceptBookingAtomicallyAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<bool> RejectBookingOfferAsync(
        Guid factoryId,
        Guid driverId,
        Guid bookingId,
        string? reason,
        DateTimeOffset utcNow,
        CancellationToken ct = default);
}

public sealed class AtomicBookingAcceptanceService
{
    private readonly IAtomicBookingAcceptanceRepository _acceptanceRepo;
    private readonly IFactoryRepository _factories;
    private readonly BookingRoutingService _bookingRouting;
    private readonly ITrackingRepository _trackingRepo;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IRealtimeNotifier _notifier;
    private readonly IAuditLogger _audit;

    public AtomicBookingAcceptanceService(
        IAtomicBookingAcceptanceRepository acceptanceRepo,
        IFactoryRepository factories,
        BookingRoutingService bookingRouting,
        ITrackingRepository trackingRepo,
        ICurrentFactoryContext context,
        IClock clock,
        IRealtimeNotifier notifier,
        IAuditLogger audit)
    {
        _acceptanceRepo = acceptanceRepo;
        _factories = factories;
        _bookingRouting = bookingRouting;
        _trackingRepo = trackingRepo;
        _context = context;
        _clock = clock;
        _notifier = notifier;
        _audit = audit;
    }

    public async Task<AcceptBookingResponseDto> AcceptAsync(Guid bookingId, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope || _context.ContextType != ContextType.DriverPortal || _context.DriverId is null)
            throw new AppDomainException("DRIVER_CONTEXT_REQUIRED", "An authorized driver device context is required.", 403);

        var factoryId = _context.FactoryId;
        var driverId = _context.DriverId.Value;
        var now = _clock.UtcNow;

        var outcome = await _acceptanceRepo.TryAcceptBookingAtomicallyAsync(factoryId, driverId, bookingId, now, ct);
        if (!outcome.Succeeded)
        {
            await _audit.LogAsync(
                factoryId,
                ActorType.DriverPortal,
                driverId.ToString(),
                "BOOKING_ACCEPT_REJECTED",
                "Booking",
                bookingId.ToString(),
                outcome: "CONFLICT",
                metadata: new { outcome.Error.Code, outcome.Error.Message },
                ct: ct);

            throw new AppDomainException(outcome.Error);
        }

        // Open active tracking session immediately upon driver acceptance
        await _trackingRepo.GetOrCreateSessionAsync(factoryId, bookingId, driverId, now, ct);

        var driverAccept = outcome.DriverAcceptDto!;
        var bookingDto = outcome.BookingDto!;

        // Compute and persist real A* Driver->Pickup route using the driver's real GPS position (no synthetic straight-line fallback)
        RouteSummaryDto? routeSummary = driverAccept.RouteToPickup;
        if (bookingDto.AssignedDriver is not null && driverAccept.Pickup is not null)
        {
            var routeResult = await _bookingRouting.CalculateInitialPickupRouteOnAcceptAsync(
                factoryId,
                bookingId,
                bookingDto.AssignedDriver.CurrentLatitude,
                bookingDto.AssignedDriver.CurrentLongitude,
                ct);

            if (routeResult.IsSuccess)
            {
                var d = routeResult.Value;
                routeSummary = new RouteSummaryDto(
                    d.LegType,
                    d.TotalDistanceMeters,
                    d.EstimatedDurationSeconds,
                    d.Polyline,
                    d.NodeIds,
                    d.IsAvailable,
                    d.UnavailableReason,
                    d.RouteId,
                    d.EdgeIds,
                    d.StartNodeId,
                    d.DestinationNodeId,
                    d.AlgorithmIdentifier,
                    d.CalculatedAtUtc,
                    d.RouteStatus);
            }
            else
            {
                routeSummary = new RouteSummaryDto(
                    "LEG_TO_PICKUP",
                    0,
                    0,
                    [],
                    [],
                    false,
                    routeResult.Error.Code);
            }
        }

        driverAccept = driverAccept with { RouteToPickup = routeSummary };
        bookingDto = bookingDto with { ActiveRoute = routeSummary };

        foreach (var loserId in outcome.LosingDriverIds)
        {
            await _notifier.NotifyBookingOfferClosedAsync(factoryId, loserId, new BookingOfferClosedDto(bookingId, "ACCEPTED_BY_OTHER"), ct);
        }

        await _notifier.NotifyBookingAcceptedAsync(factoryId, bookingId, bookingDto, ct);
        await _notifier.NotifyBookingStatusChangedAsync(
            factoryId,
            bookingId,
            driverId,
            BookingStatus.SearchingForDriver,
            BookingStatus.Accepted,
            now,
            $"Accepted by driver {driverId}",
            ct);

        await _audit.LogAsync(
            factoryId,
            ActorType.DriverPortal,
            driverId.ToString(),
            "BOOKING_ACCEPTED",
            "Booking",
            bookingId.ToString(),
            metadata: new { asset = driverAccept.AllocatedMheAsset.AssetNumber, hasValidRoute = routeSummary?.IsAvailable ?? false },
            ct: ct);

        return driverAccept;
    }

    public async Task RejectAsync(Guid bookingId, RejectBookingRequestDto request, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope || _context.ContextType != ContextType.DriverPortal || _context.DriverId is null)
            throw new AppDomainException("DRIVER_CONTEXT_REQUIRED", "An authorized driver device context is required.", 403);

        var now = _clock.UtcNow;
        var ok = await _acceptanceRepo.RejectBookingOfferAsync(_context.FactoryId, _context.DriverId.Value, bookingId, request.Reason, now, ct);
        if (!ok)
            throw new AppDomainException("OFFER_NOT_PENDING", "No active pending booking request exists for this driver.", 409);

        await _notifier.NotifyBookingRejectedAsync(_context.FactoryId, bookingId, _context.DriverId.Value, request.Reason, now, ct);
        await _audit.LogAsync(
            _context.FactoryId,
            ActorType.DriverPortal,
            _context.DriverId.Value.ToString(),
            "BOOKING_OFFER_REJECTED",
            "Booking",
            bookingId.ToString(),
            metadata: new { reason = request.Reason },
            ct: ct);
    }
}
