using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using MHE.Application.DTOs;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Notifications;
using MHE.Application.Modules.Tracking;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.API.Hubs;

public static class HubClaimsExtensions
{
    public static Guid GetFactoryId(this ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst("factory_id")?.Value;
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    public static ContextType? GetContextType(this ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst("context_type")?.Value;
        return Enum.TryParse<ContextType>(raw, out var ct) ? ct : null;
    }

    public static Guid? GetDriverId(this ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst("driver_id")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public static Guid? GetProvisionedContextId(this ClaimsPrincipal? principal)
    {
        var raw = principal?.FindFirst("provisioned_context_id")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    public static string? GetDeviceCode(this ClaimsPrincipal? principal) =>
        principal?.FindFirst("device_code")?.Value;
}

public sealed class BookingHub : Hub
{
    private readonly MheDbContext _db;

    public BookingHub(MheDbContext db) => _db = db;

    public override async Task OnConnectedAsync()
    {
        var factoryId = Context.User.GetFactoryId();
        var ctxType = Context.User.GetContextType();
        if (factoryId == Guid.Empty || ctxType is not (ContextType.UserPortal or ContextType.FactoryAdmin))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"factory-users:{factoryId}");
        await base.OnConnectedAsync();
    }

    public async Task SubscribeBooking(Guid bookingId)
    {
        var factoryId = Context.User.GetFactoryId();
        if (factoryId == Guid.Empty)
            throw new HubException("UNAUTHORIZED_CONTEXT");

        var belongsToFactory = await _db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(b => b.Id == bookingId && b.FactoryId == factoryId);

        if (!belongsToFactory)
            throw new HubException("BOOKING_ACCESS_DENIED");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"booking:{bookingId}");
    }

    public async Task UnsubscribeBooking(Guid bookingId) =>
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"booking:{bookingId}");
}

public sealed class DriverHub : Hub
{
    private readonly MheDbContext _db;
    private readonly TrackingIngestionService _trackingIngestion;
    private readonly CurrentFactoryContext _currentContext;

    public DriverHub(
        MheDbContext db,
        TrackingIngestionService trackingIngestion,
        CurrentFactoryContext currentContext)
    {
        _db = db;
        _trackingIngestion = trackingIngestion;
        _currentContext = currentContext;
    }

    public override async Task OnConnectedAsync()
    {
        var factoryId = Context.User.GetFactoryId();
        var ctxType = Context.User.GetContextType();
        var driverId = Context.User.GetDriverId();

        if (factoryId == Guid.Empty || ctxType != ContextType.DriverPortal || !driverId.HasValue)
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, $"driver:{driverId.Value}");
        await Groups.AddToGroupAsync(Context.ConnectionId, $"factory-drivers:{factoryId}");
        await base.OnConnectedAsync();
    }

    public async Task Heartbeat(double? latitude, double? longitude)
    {
        var factoryId = Context.User.GetFactoryId();
        var driverId = Context.User.GetDriverId();
        if (factoryId == Guid.Empty || !driverId.HasValue) return;

        var avail = await _db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(d => d.FactoryId == factoryId && d.DriverId == driverId.Value);

        if (avail is null) return;

        var now = DateTimeOffset.UtcNow;
        avail.LastHeartbeatAt = now;
        avail.IsOnline = avail.Status != DriverAvailabilityStatus.Offline;
        if (latitude.HasValue && longitude.HasValue && Domain.Common.GeoMath.IsValidCoordinate(latitude.Value, longitude.Value))
        {
            avail.CurrentLatitude = latitude.Value;
            avail.CurrentLongitude = longitude.Value;
            avail.LastLocationAt = now;
        }
        avail.UpdatedAt = now;
        await _db.SaveChangesAsync();
    }

    public async Task<BatchLocationSyncResponseDto> SendDriverLocation(RecordLocationRequestDto point)
    {
        var factoryId = Context.User.GetFactoryId();
        var ctxType = Context.User.GetContextType();
        var driverId = Context.User.GetDriverId();
        if (factoryId == Guid.Empty || ctxType != ContextType.DriverPortal || !driverId.HasValue)
            throw new HubException("DRIVER_CONTEXT_REQUIRED");

        _currentContext.SetAuthorized(
            factoryId,
            ContextType.DriverPortal,
            Context.User.GetProvisionedContextId() ?? Guid.Empty,
            driverId,
            Context.User.GetDeviceCode() ?? "DRIVER_HUB");

        return await _trackingIngestion.RecordBatchAsync(
            new BatchLocationSyncRequestDto([point]),
            isOfflineSynced: false,
            Context.ConnectionAborted);
    }
}

public sealed class TrackingHub : Hub
{
    private readonly MheDbContext _db;

    public TrackingHub(MheDbContext db) => _db = db;

    public override async Task OnConnectedAsync()
    {
        var factoryId = Context.User.GetFactoryId();
        if (factoryId == Guid.Empty)
        {
            Context.Abort();
            return;
        }

        if (Context.User.GetContextType() == ContextType.FactoryAdmin)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"factory-dispatchers:{factoryId}");
        }

        await base.OnConnectedAsync();
    }

    public async Task SubscribeTracking(Guid bookingId)
    {
        var factoryId = Context.User.GetFactoryId();
        var ctxType = Context.User.GetContextType();
        var driverId = Context.User.GetDriverId();

        var booking = await _db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == bookingId && b.FactoryId == factoryId);

        if (booking is null)
            throw new HubException("TRACKING_ACCESS_DENIED");

        if (ctxType == ContextType.DriverPortal && booking.AssignedDriverId != driverId)
            throw new HubException("TRACKING_ACCESS_DENIED");

        await Groups.AddToGroupAsync(Context.ConnectionId, $"tracking:{bookingId}");
    }
}

public sealed class SignalRRealtimeNotifier : IRealtimeNotifier
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IHubContext<BookingHub> _bookingHub;
    private readonly IHubContext<DriverHub> _driverHub;
    private readonly IHubContext<TrackingHub> _trackingHub;
    private readonly MheDbContext _db;
    private readonly IEnterpriseNotificationDispatcher? _enterpriseNotifications;

    public SignalRRealtimeNotifier(
        IHubContext<BookingHub> bookingHub,
        IHubContext<DriverHub> driverHub,
        IHubContext<TrackingHub> trackingHub,
        MheDbContext db,
        IEnterpriseNotificationDispatcher? enterpriseNotifications = null)
    {
        _bookingHub = bookingHub;
        _driverHub = driverHub;
        _trackingHub = trackingHub;
        _db = db;
        _enterpriseNotifications = enterpriseNotifications;
    }

    public async Task NotifyNewBookingRequestAsync(Guid factoryId, Guid driverId, IncomingBookingRequestDto offer, CancellationToken ct = default)
    {
        await _driverHub.Clients.Group($"driver:{driverId}").SendAsync("NewBookingRequest", offer, ct);
        await PersistNotificationAsync(factoryId, offer.BookingId, "DRIVER_HUB", driverId.ToString(), "NewBookingRequest", offer, ct);
    }

    public async Task NotifyBookingOfferClosedAsync(Guid factoryId, Guid driverId, BookingOfferClosedDto payload, CancellationToken ct = default)
    {
        await _driverHub.Clients.Group($"driver:{driverId}").SendAsync("BookingOfferClosed", payload, ct);
    }

    public async Task NotifyBookingSearchProgressAsync(Guid factoryId, Guid bookingId, BookingSearchProgressDto progress, CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("BookingSearchProgress", progress, ct);
    }

    public async Task NotifyBookingAcceptedAsync(Guid factoryId, Guid bookingId, BookingResponseDto booking, CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("BookingAccepted", booking, ct);
        await PersistNotificationAsync(factoryId, bookingId, "BOOKING_HUB", bookingId.ToString(), "BookingAccepted", booking, ct);
        if (_enterpriseNotifications is not null)
        {
            await _enterpriseNotifications.DispatchEventAsync(
                factoryId,
                bookingId,
                "DRIVER_ASSIGNED",
                booking.BookingReference,
                new Dictionary<string, string>
                {
                    ["driverCode"] = booking.AssignedDriver?.DriverCode ?? "ASSIGNED",
                    ["assetNumber"] = booking.AllocatedMheAsset?.AssetNumber ?? "ALLOCATED"
                },
                $"booking:{bookingId}:accepted",
                ct: ct);
        }
    }

    public async Task NotifyBookingRejectedAsync(Guid factoryId, Guid bookingId, Guid driverId, string? reason, DateTimeOffset rejectedAtUtc, CancellationToken ct = default)
    {
        var payload = new { bookingId, driverId, reason, rejectedAtUtc };
        await _trackingHub.Clients.Group($"factory-dispatchers:{factoryId}").SendAsync("BookingRejected", payload, ct);
        await PersistNotificationAsync(factoryId, bookingId, "TRACKING_HUB", factoryId.ToString(), "BookingRejected", payload, ct);
    }

    public async Task NotifyNoDriverFoundAsync(Guid factoryId, Guid bookingId, int finalRadiusMeters, CancellationToken ct = default)
    {
        var payload = new { bookingId, finalRadiusMeters, retryAllowed = true };
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("NoDriverFound", payload, ct);
        await PersistNotificationAsync(factoryId, bookingId, "BOOKING_HUB", bookingId.ToString(), "NoDriverFound", payload, ct);
    }

    public async Task NotifyBookingStatusChangedAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? assignedDriverId,
        BookingStatus? previousStatus,
        BookingStatus newStatus,
        DateTimeOffset occurredAtUtc,
        string? reason,
        CancellationToken ct = default)
    {
        var payload = new
        {
            bookingId,
            previousStatus = previousStatus?.ToSnakeUpper(),
            newStatus = newStatus.ToSnakeUpper(),
            occurredAtUtc,
            reason
        };

        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("BookingStatusChanged", payload, ct);
        if (assignedDriverId.HasValue)
        {
            await _driverHub.Clients.Group($"driver:{assignedDriverId.Value}").SendAsync("BookingStatusChanged", payload, ct);
        }
    }

    public async Task NotifyDriverLocationUpdatedAsync(Guid factoryId, Guid bookingId, DriverLocationUpdatedDto location, CancellationToken ct = default)
    {
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("DriverLocationUpdated", location, ct);
        await _trackingHub.Clients.Group($"factory-dispatchers:{factoryId}").SendAsync("DriverLocationUpdated", location, ct);
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("DriverLocationUpdated", location, ct);
        await _driverHub.Clients.Group($"driver:{location.DriverId}").SendAsync("DriverLocationUpdated", location, ct);
    }

    public async Task NotifyRouteUpdatedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteUpdatedEventDto routeEvent, CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("RouteUpdated", routeEvent, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("RouteUpdated", routeEvent, ct);
        if (assignedDriverId.HasValue)
        {
            await _driverHub.Clients.Group($"driver:{assignedDriverId.Value}").SendAsync("RouteUpdated", routeEvent, ct);
        }
    }

    public async Task NotifyRouteDeviationDetectedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteDeviationDetectedDto deviationEvent, CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("RouteDeviationDetected", deviationEvent, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("RouteDeviationDetected", deviationEvent, ct);
        await _trackingHub.Clients.Group($"factory-dispatchers:{factoryId}").SendAsync("RouteDeviationDetected", deviationEvent, ct);
        if (assignedDriverId.HasValue)
        {
            await _driverHub.Clients.Group($"driver:{assignedDriverId.Value}").SendAsync("RouteDeviationDetected", deviationEvent, ct);
        }
        await PersistNotificationAsync(factoryId, bookingId, "TRACKING_HUB", bookingId.ToString(), "RouteDeviationDetected", deviationEvent, ct);
    }

    public async Task NotifyPickupOtpGeneratedAsync(Guid factoryId, Guid bookingId, PickupOtpGeneratedEventDto payload, CancellationToken ct = default)
    {
        // Plaintext OTP is delivered STRICTLY to the authorized User Portal booking group (never to DriverHub or DB notifications).
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("PickupOtpGenerated", payload, ct);
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("OtpGeneratedForUser", payload, ct);
        await PersistNotificationAsync(
            factoryId,
            bookingId,
            "BOOKING_HUB",
            bookingId.ToString(),
            "PickupOtpGenerated",
            new
            {
                payload.BookingId,
                payload.OtpId,
                otpCode = "[REDACTED]",
                payload.ExpiresAtUtc,
                payload.ResendAvailableAtUtc,
                payload.GenerationSequence
            },
            ct);
    }

    public async Task NotifyPickupVerificationStatusChangedAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? assignedDriverId,
        PickupVerificationStatusChangedDto payload,
        CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("PickupVerificationStatusChanged", payload, ct);
        if (assignedDriverId.HasValue)
        {
            await _driverHub.Clients.Group($"driver:{assignedDriverId.Value}").SendAsync("PickupVerificationStatusChanged", payload, ct);
        }
    }

    public async Task NotifyPickupVerifiedAsync(
        Guid factoryId,
        Guid bookingId,
        Guid driverId,
        PickupVerifiedEventDto payload,
        CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("PickupVerified", payload, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("PickupVerified", payload, ct);
        await _driverHub.Clients.Group($"driver:{driverId}").SendAsync("PickupVerified", payload, ct);
        await PersistNotificationAsync(factoryId, bookingId, "BOOKING_HUB", bookingId.ToString(), "PickupVerified", payload, ct);
        if (_enterpriseNotifications is not null)
        {
            await _enterpriseNotifications.DispatchEventAsync(
                factoryId,
                bookingId,
                "PICKUP_VERIFIED",
                bookingId.ToString("N")[..8].ToUpperInvariant(),
                new Dictionary<string, string>(),
                $"booking:{bookingId}:pickup-verified",
                ct: ct);
        }
    }

    public async Task NotifyDestinationRouteAvailableAsync(
        Guid factoryId,
        Guid bookingId,
        Guid driverId,
        RouteDetailsDto route,
        CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("DestinationRouteAvailable", route, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("DestinationRouteAvailable", route, ct);
        await _driverHub.Clients.Group($"driver:{driverId}").SendAsync("DestinationRouteAvailable", route, ct);
    }

    public async Task NotifyDeliveryCompletionPendingAsync(
        Guid factoryId,
        Guid bookingId,
        Guid driverId,
        DeliveryCompletionPendingEventDto payload,
        CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("DeliveryCompletionPending", payload, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("DeliveryCompletionPending", payload, ct);
        await _driverHub.Clients.Group($"driver:{driverId}").SendAsync("DeliveryCompletionPending", payload, ct);
        await PersistNotificationAsync(factoryId, bookingId, "BOOKING_HUB", bookingId.ToString(), "DeliveryCompletionPending", payload, ct);
    }

    public async Task NotifyDeliveryCompletedAsync(
        Guid factoryId,
        Guid bookingId,
        Guid? driverId,
        DeliveryCompletedEventDto payload,
        CancellationToken ct = default)
    {
        await _bookingHub.Clients.Group($"booking:{bookingId}").SendAsync("DeliveryCompleted", payload, ct);
        await _trackingHub.Clients.Group($"tracking:{bookingId}").SendAsync("DeliveryCompleted", payload, ct);
        await _trackingHub.Clients.Group($"factory-dispatchers:{factoryId}").SendAsync("DeliveryCompleted", payload, ct);
        if (driverId.HasValue)
        {
            await _driverHub.Clients.Group($"driver:{driverId.Value}").SendAsync("DeliveryCompleted", payload, ct);
        }
        await PersistNotificationAsync(factoryId, bookingId, "BOOKING_HUB", bookingId.ToString(), "DeliveryCompleted", payload, ct);
        if (_enterpriseNotifications is not null)
        {
            await _enterpriseNotifications.DispatchEventAsync(
                factoryId,
                bookingId,
                "DELIVERY_COMPLETED",
                bookingId.ToString("N")[..8].ToUpperInvariant(),
                new Dictionary<string, string>(),
                $"booking:{bookingId}:delivery-completed",
                ct: ct);
        }
    }

    public async Task NotifyOperationalAlertAsync(Guid factoryId, OperationalAlertDto alert, bool isNew, CancellationToken ct = default)
    {
        var eventName = isNew ? "OperationalAlertRaised" : "OperationalAlertUpdated";
        await _trackingHub.Clients.Group($"factory-dispatchers:{factoryId}").SendAsync(eventName, alert, ct);
    }

    private async Task PersistNotificationAsync(
        Guid factoryId,
        Guid? bookingId,
        string channel,
        string recipient,
        string eventName,
        object payload,
        CancellationToken ct)
    {
        try
        {
            _db.Notifications.Add(new Notification
            {
                FactoryId = factoryId,
                BookingId = bookingId,
                TargetChannel = channel,
                TargetRecipientId = recipient,
                EventName = eventName,
                PayloadJson = JsonSerializer.Serialize(payload, JsonOpts),
                IsDelivered = true,
                CreatedAt = DateTimeOffset.UtcNow,
                DeliveredAt = DateTimeOffset.UtcNow
            });
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            // Non-blocking audit persistence for transient notification records
        }
    }
}
