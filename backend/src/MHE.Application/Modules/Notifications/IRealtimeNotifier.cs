using MHE.Application.DTOs;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Notifications;

public interface IRealtimeNotifier
{
    Task NotifyNewBookingRequestAsync(Guid factoryId, Guid driverId, IncomingBookingRequestDto offer, CancellationToken ct = default);
    Task NotifyBookingOfferClosedAsync(Guid factoryId, Guid driverId, BookingOfferClosedDto payload, CancellationToken ct = default);
    Task NotifyBookingSearchProgressAsync(Guid factoryId, Guid bookingId, BookingSearchProgressDto progress, CancellationToken ct = default);
    Task NotifyBookingAcceptedAsync(Guid factoryId, Guid bookingId, BookingResponseDto booking, CancellationToken ct = default);
    Task NotifyBookingRejectedAsync(Guid factoryId, Guid bookingId, Guid driverId, string? reason, DateTimeOffset rejectedAtUtc, CancellationToken ct = default);
    Task NotifyNoDriverFoundAsync(Guid factoryId, Guid bookingId, int finalRadiusMeters, CancellationToken ct = default);
    Task NotifyBookingStatusChangedAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? assignedDriverId,
        BookingStatus? previousStatus,
        BookingStatus newStatus,
        DateTimeOffset occurredAtUtc,
        string? reason,
        CancellationToken ct = default);
    Task NotifyDriverLocationUpdatedAsync(Guid factoryId, Guid bookingId, DriverLocationUpdatedDto location, CancellationToken ct = default);
    Task NotifyRouteUpdatedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteUpdatedEventDto routeEvent, CancellationToken ct = default);
    Task NotifyRouteDeviationDetectedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteDeviationDetectedDto deviationEvent, CancellationToken ct = default);
    Task NotifyPickupOtpGeneratedAsync(Guid factoryId, Guid bookingId, PickupOtpGeneratedEventDto payload, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyPickupVerificationStatusChangedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, PickupVerificationStatusChangedDto payload, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyPickupVerifiedAsync(Guid factoryId, Guid bookingId, Guid driverId, PickupVerifiedEventDto payload, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyDestinationRouteAvailableAsync(Guid factoryId, Guid bookingId, Guid driverId, RouteDetailsDto route, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyDeliveryCompletionPendingAsync(Guid factoryId, Guid bookingId, Guid driverId, DeliveryCompletionPendingEventDto payload, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyDeliveryCompletedAsync(Guid factoryId, Guid bookingId, Guid? driverId, DeliveryCompletedEventDto payload, CancellationToken ct = default) => Task.CompletedTask;
    Task NotifyOperationalAlertAsync(Guid factoryId, OperationalAlertDto alert, bool isNew, CancellationToken ct = default) => Task.CompletedTask;
}
