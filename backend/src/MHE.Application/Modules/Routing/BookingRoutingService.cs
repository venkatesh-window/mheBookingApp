using System.Text.Json;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Drivers;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.Application.Modules.Routing;

public interface IRouteRepository
{
    Task<Route?> GetActiveRouteForBookingAsync(Guid factoryId, Guid bookingId, RouteLegType? legType = null, CancellationToken ct = default);
    Task<Route?> GetRouteByIdAsync(Guid factoryId, Guid routeId, CancellationToken ct = default);
    Task<Route> SaveNewActiveRouteAsync(Route routeEntity, bool supersedeExistingOfLeg, CancellationToken ct = default);
}

public interface IPersistedRouteTrackingReader
{
    Task<DriverLocation?> GetLatestBookingLocationAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default);
}

public sealed class BookingRoutingService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IRouteRepository _routes;
    private readonly IBookingRepository _bookings;
    private readonly IDriverRepository _drivers;
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly IRoutingService _routingService;
    private readonly IPersistedRouteTrackingReader _trackingReader;
    private readonly IRealtimeNotifier _notifier;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public BookingRoutingService(
        IRouteRepository routes,
        IBookingRepository bookings,
        IDriverRepository drivers,
        IFactoryRoadGraphRepository roadGraphRepo,
        IRoutingService routingService,
        IPersistedRouteTrackingReader trackingReader,
        IRealtimeNotifier notifier,
        ICurrentFactoryContext context,
        IClock clock,
        IAuditLogger audit)
    {
        _routes = routes;
        _bookings = bookings;
        _drivers = drivers;
        _roadGraphRepo = roadGraphRepo;
        _routingService = routingService;
        _trackingReader = trackingReader;
        _notifier = notifier;
        _context = context;
        _clock = clock;
        _audit = audit;
    }

    public async Task<RouteDetailsDto> GetActiveRouteAsync(Guid bookingId, CancellationToken ct = default)
    {
        var booking = await EnsureAuthorizedBookingAccessAsync(bookingId, ct);
        var active = await _routes.GetActiveRouteForBookingAsync(_context.FactoryId, booking.Id, null, ct);

        if (active is null)
        {
            return new RouteDetailsDto(
                Guid.Empty,
                booking.FactoryId,
                booking.Id,
                ResolveDefaultLegType(booking.Status).ToSnakeUpper(),
                0,
                null,
                null,
                [],
                [],
                [],
                0,
                0,
                _clock.UtcNow,
                "ASTAR_HAVERSINE_V1",
                "NO_VALID_ROUTE",
                false,
                "NO_VALID_ROUTE");
        }

        return ToDetailsDto(active);
    }

    public async Task<RouteDetailsDto> GetRouteByIdAsync(Guid routeId, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var route = await _routes.GetRouteByIdAsync(_context.FactoryId, routeId, ct)
            ?? throw new AppDomainException("ROUTE_NOT_FOUND", "Route not found in your authorized factory.", 404);

        if (_context.ContextType == ContextType.DriverPortal)
        {
            var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, route.BookingId, ct);
            if (booking is null || booking.AssignedDriverId != _context.DriverId)
                throw new AppDomainException("FORBIDDEN_BOOKING_ROUTE", "Drivers may only access routes for their own assigned bookings.", 403);
        }

        return ToDetailsDto(route);
    }

    public async Task<RouteDetailsDto> CalculateOrRecalculateAsync(
        Guid bookingId,
        CalculateRouteRequestDto? request,
        bool isRecalculation,
        string triggerReason,
        CancellationToken ct = default)
    {
        var booking = await EnsureAuthorizedBookingAccessAsync(bookingId, ct);
        var res = await CalculateAndPersistInternalAsync(
            booking,
            request,
            isRecalculation,
            triggerReason,
            broadcastUpdate: true,
            ct);

        if (res.IsFailure)
            throw new AppDomainException(res.Error);

        return res.Value;
    }

    public async Task<Result<RouteDetailsDto>> CalculateInitialPickupRouteOnAcceptAsync(
        Guid factoryId,
        Guid bookingId,
        double? driverLatitude,
        double? driverLongitude,
        CancellationToken ct = default)
    {
        var booking = await _bookings.GetBookingByIdAsync(factoryId, bookingId, ct);
        if (booking is null)
            return Result.Failure<RouteDetailsDto>(new DomainError("BOOKING_NOT_FOUND", "Booking not found.", 404));

        var req = new CalculateRouteRequestDto(
            LegType: "LEG_TO_PICKUP",
            OriginLatitude: driverLatitude,
            OriginLongitude: driverLongitude);

        return await CalculateAndPersistInternalAsync(
            booking,
            req,
            isRecalculation: false,
            triggerReason: "BOOKING_ACCEPTED",
            broadcastUpdate: false,
            ct);
    }

    public async Task<Result<RouteDetailsDto>> TryRecalculateAfterDeviationAsync(
        Guid factoryId,
        Guid bookingId,
        double driverLatitude,
        double driverLongitude,
        Guid? matchedEdgeId,
        double? driverHeadingDeg,
        double? accuracyMeters,
        CancellationToken ct = default)
    {
        var booking = await _bookings.GetBookingByIdAsync(factoryId, bookingId, ct);
        if (booking is null)
            return Result.Failure<RouteDetailsDto>(new DomainError("BOOKING_NOT_FOUND", "Booking not found.", 404));

        var legType = ResolveDefaultLegType(booking.Status);
        var req = new CalculateRouteRequestDto(
            LegType: legType.ToSnakeUpper(),
            OriginLatitude: driverLatitude,
            OriginLongitude: driverLongitude);

        return await CalculateAndPersistInternalAsync(
            booking,
            req,
            isRecalculation: true,
            triggerReason: "ROUTE_DEVIATION_DETECTED",
            broadcastUpdate: true,
            ct,
            preferredStartEdgeId: matchedEdgeId,
            driverHeadingDeg: driverHeadingDeg,
            driverAccuracyMeters: accuracyMeters);
    }

    private async Task<Result<RouteDetailsDto>> CalculateAndPersistInternalAsync(
        Booking booking,
        CalculateRouteRequestDto? request,
        bool isRecalculation,
        string triggerReason,
        bool broadcastUpdate,
        CancellationToken ct,
        Guid? preferredStartEdgeId = null,
        double? driverHeadingDeg = null,
        double? driverAccuracyMeters = null)
    {
        var legType = ParseLegType(request?.LegType, booking.Status);
        var optMode = ParseOptimizationMode(request?.OptimizationMode);

        var graph = await _roadGraphRepo.GetFactoryGraphAsync(booking.FactoryId, ct);
        if (!graph.HasNavigableNetwork)
        {
            return Result.Failure<RouteDetailsDto>(new DomainError(
                "NO_VALID_ROUTE",
                "Factory road network dataset is unavailable; cannot calculate route.",
                422));
        }

        var pickup = booking.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Pickup);
        var drop = booking.Locations.FirstOrDefault(l => l.Role == BookingLocationRole.Drop);
        if (pickup is null || drop is null)
        {
            return Result.Failure<RouteDetailsDto>(new DomainError(
                "BOOKING_LOCATIONS_MISSING",
                "Booking pickup or drop location is missing.",
                422));
        }

        double? originLat = request?.OriginLatitude;
        double? originLon = request?.OriginLongitude;
        double? destLat = request?.DestinationLatitude;
        double? destLon = request?.DestinationLongitude;

        if (legType == RouteLegType.LegToPickup)
        {
            if (originLat is null || originLon is null)
            {
                var latestLoc = await _trackingReader.GetLatestBookingLocationAsync(booking.FactoryId, booking.Id, ct);
                if (latestLoc is not null)
                {
                    originLat = latestLoc.RawLatitude;
                    originLon = latestLoc.RawLongitude;
                    preferredStartEdgeId ??= latestLoc.MatchedEdgeId;
                    driverHeadingDeg ??= latestLoc.HeadingDeg;
                    driverAccuracyMeters ??= latestLoc.AccuracyMeters;
                }
                else if (booking.AssignedDriverId.HasValue)
                {
                    var avail = await _drivers.GetDriverAvailabilityAsync(booking.FactoryId, booking.AssignedDriverId.Value, ct);
                    originLat = avail?.CurrentLatitude;
                    originLon = avail?.CurrentLongitude;
                }
            }

            destLat ??= pickup.Latitude;
            destLon ??= pickup.Longitude;
        }
        else
        {
            if (originLat is null || originLon is null)
            {
                if (isRecalculation)
                {
                    var latestLoc = await _trackingReader.GetLatestBookingLocationAsync(booking.FactoryId, booking.Id, ct);
                    if (latestLoc is not null)
                    {
                        originLat = latestLoc.RawLatitude;
                        originLon = latestLoc.RawLongitude;
                        preferredStartEdgeId ??= latestLoc.MatchedEdgeId;
                        driverHeadingDeg ??= latestLoc.HeadingDeg;
                        driverAccuracyMeters ??= latestLoc.AccuracyMeters;
                    }
                }

                originLat ??= pickup.Latitude;
                originLon ??= pickup.Longitude;
            }

            destLat ??= drop.Latitude;
            destLon ??= drop.Longitude;
        }

        if ((!originLat.HasValue || !originLon.HasValue) && !(request?.StartNodeId.HasValue ?? false))
        {
            return Result.Failure<RouteDetailsDto>(new DomainError(
                "DRIVER_LOCATION_UNAVAILABLE",
                "Driver GPS position is unavailable; cannot start driver-to-pickup route calculation.",
                422));
        }

        var (weightKg, heightM, widthM) = ExtractMhePhysicalSpecs(booking);

        var routeReq = new RouteRequest(
            booking.FactoryId,
            originLat ?? 0,
            originLon ?? 0,
            destLat!.Value,
            destLon!.Value,
            booking.MheType.Code,
            AssetWeightKg: weightKg,
            AssetHeightMeters: heightM,
            AssetWidthMeters: widthM,
            OptimizationMode: optMode,
            PreferredStartEdgeId: preferredStartEdgeId,
            DriverHeadingDeg: driverHeadingDeg,
            DriverAccuracyMeters: driverAccuracyMeters,
            MheDefaultSpeedMps: booking.MheType.DefaultSpeedMps,
            ExplicitStartNodeId: request?.StartNodeId,
            ExplicitDestinationNodeId: request?.DestinationNodeId);

        var calc = await _routingService.CalculateRouteAsync(routeReq, legType, ct);
        if (calc.IsFailure)
            return Result.Failure<RouteDetailsDto>(calc.Error);

        var r = calc.Value;
        var entity = new Route
        {
            BookingId = booking.Id,
            FactoryId = booking.FactoryId,
            LegType = legType,
            IsActive = true,
            StartNodeId = r.StartNodeId,
            DestinationNodeId = r.DestinationNodeId,
            NodeIdsJson = JsonSerializer.Serialize(r.NodeIds, JsonOpts),
            EdgeIdsJson = JsonSerializer.Serialize(r.EdgeIds, JsonOpts),
            PolylineGeoJson = JsonSerializer.Serialize(r.PolylineCoordinates, JsonOpts),
            TotalDistanceMeters = r.TotalDistanceMeters,
            EstimatedDurationSeconds = r.EstimatedDurationSeconds,
            AlgorithmIdentifier = r.AlgorithmIdentifier,
            RouteStatus = isRecalculation ? "RECALCULATED" : "VALID",
            CalculatedAt = r.CalculatedAtUtc ?? _clock.UtcNow
        };

        var saved = await _routes.SaveNewActiveRouteAsync(entity, supersedeExistingOfLeg: true, ct);
        var details = ToDetailsDto(saved);

        var actorType = _context.ContextType switch
        {
            ContextType.DriverPortal => ActorType.DriverPortal,
            ContextType.FactoryAdmin => ActorType.FactoryAdmin,
            ContextType.UserPortal => ActorType.UserPortal,
            _ => ActorType.SystemWorker
        };
        var actorId = _context.DriverId?.ToString() ?? _context.DeviceOrStationCode ?? "ROUTING_ENGINE";

        await _audit.LogAsync(
            booking.FactoryId,
            actorType,
            actorId,
            isRecalculation ? "ROUTE_RECALCULATED" : "ROUTE_CALCULATED",
            "Route",
            saved.Id.ToString(),
            metadata: new { bookingId = booking.Id, leg = legType.ToSnakeUpper(), saved.RouteVersion, saved.TotalDistanceMeters },
            ct: ct);

        if (broadcastUpdate)
        {
            await _notifier.NotifyRouteUpdatedAsync(
                booking.FactoryId,
                booking.Id,
                booking.AssignedDriverId,
                new RouteUpdatedEventDto(booking.Id, booking.FactoryId, details, triggerReason, _clock.UtcNow),
                ct);
        }

        return Result.Success(details);
    }

    private async Task<Booking> EnsureAuthorizedBookingAccessAsync(Guid bookingId, CancellationToken ct)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        if (_context.ContextType == ContextType.DriverPortal && booking.AssignedDriverId != _context.DriverId)
            throw new AppDomainException("FORBIDDEN_BOOKING_ROUTE", "Drivers can only view or calculate routes for bookings assigned to them.", 403);

        return booking;
    }

    public static RouteSummaryDto ToSummaryDto(Route r) =>
        new(
            r.LegType.ToSnakeUpper(),
            r.TotalDistanceMeters,
            r.EstimatedDurationSeconds,
            JsonSerializer.Deserialize<List<double[]>>(r.PolylineGeoJson, JsonOpts) ?? [],
            JsonSerializer.Deserialize<List<Guid>>(r.NodeIdsJson, JsonOpts) ?? [],
            true,
            null,
            r.Id,
            JsonSerializer.Deserialize<List<Guid>>(r.EdgeIdsJson, JsonOpts) ?? [],
            r.StartNodeId,
            r.DestinationNodeId,
            r.AlgorithmIdentifier,
            r.CalculatedAt,
            r.RouteStatus);

    public static RouteDetailsDto ToDetailsDto(Route r) =>
        new(
            r.Id,
            r.FactoryId,
            r.BookingId,
            r.LegType.ToSnakeUpper(),
            r.RouteVersion,
            r.StartNodeId,
            r.DestinationNodeId,
            JsonSerializer.Deserialize<List<Guid>>(r.NodeIdsJson, JsonOpts) ?? [],
            JsonSerializer.Deserialize<List<Guid>>(r.EdgeIdsJson, JsonOpts) ?? [],
            JsonSerializer.Deserialize<List<double[]>>(r.PolylineGeoJson, JsonOpts) ?? [],
            r.TotalDistanceMeters,
            r.EstimatedDurationSeconds,
            r.CalculatedAt,
            r.AlgorithmIdentifier,
            r.RouteStatus,
            true,
            null);

    private static RouteLegType ResolveDefaultLegType(BookingStatus status) =>
        status is BookingStatus.PickupVerified or BookingStatus.EnRouteToDestination or BookingStatus.ArrivedAtDestination or BookingStatus.Completed
            ? RouteLegType.LegToDestination
            : RouteLegType.LegToPickup;

    private static RouteLegType ParseLegType(string? raw, BookingStatus fallbackStatus)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return ResolveDefaultLegType(fallbackStatus);

        var normalized = raw.Replace("_", string.Empty, StringComparison.Ordinal);
        if (Enum.TryParse<RouteLegType>(normalized, ignoreCase: true, out var parsed))
            return parsed;

        throw new AppDomainException("INVALID_ROUTE_LEG", $"Unsupported route leg '{raw}'.", 400);
    }

    private static RouteOptimizationMode ParseOptimizationMode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return RouteOptimizationMode.ShortestDistance;

        var normalized = raw.Replace("_", string.Empty, StringComparison.Ordinal);
        if (Enum.TryParse<RouteOptimizationMode>(normalized, ignoreCase: true, out var parsed))
            return parsed;

        throw new AppDomainException("INVALID_OPTIMIZATION_MODE", $"Unsupported optimization mode '{raw}'.", 400);
    }

    private static (double? WeightKg, double? HeightMeters, double? WidthMeters) ExtractMhePhysicalSpecs(Booking booking)
    {
        double? weight = booking.RequiredCapacityKg.HasValue ? (double)booking.RequiredCapacityKg.Value : null;
        double? height = null;
        double? width = null;

        TryReadJsonSpecs(booking.MheType.SpecsJson, ref weight, ref height, ref width);
        if (booking.AllocatedMheAsset is not null)
        {
            TryReadJsonSpecs(booking.AllocatedMheAsset.AttributesJson, ref weight, ref height, ref width);
        }

        return (weight, height, width);
    }

    private static void TryReadJsonSpecs(string? json, ref double? weight, ref double? height, ref double? width)
    {
        if (string.IsNullOrWhiteSpace(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            if (TryGetDouble(root, "grossWeightKg", out var gw) || TryGetDouble(root, "weightKg", out gw))
                weight = gw;
            if (TryGetDouble(root, "heightMeters", out var hm))
                height = hm;
            if (TryGetDouble(root, "widthMeters", out var wm))
                width = wm;
        }
        catch
        {
            // Ignore malformed optional metadata JSON safely
        }
    }

    private static bool TryGetDouble(JsonElement obj, string propName, out double val)
    {
        val = 0;
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propName, StringComparison.OrdinalIgnoreCase)
                && prop.Value.ValueKind == JsonValueKind.Number
                && prop.Value.TryGetDouble(out val))
            {
                return true;
            }
        }
        return false;
    }
}
