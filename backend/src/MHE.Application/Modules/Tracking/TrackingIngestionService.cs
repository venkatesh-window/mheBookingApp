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
using MHE.Domain.Routing;
using MHE.Domain.Tracking;

namespace MHE.Application.Modules.Tracking;

public interface ITrackingRepository : IPersistedRouteTrackingReader
{
    Task<bool> ClientPointExistsAsync(Guid clientPointId, CancellationToken ct = default);
    Task<TrackingSession?> GetOrCreateSessionAsync(Guid factoryId, Guid bookingId, Guid driverId, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<TrackingSession?> GetActiveSessionAsync(Guid factoryId, Guid bookingId, CancellationToken ct = default);
    Task UpdateSessionDeviationStateAsync(
        Guid sessionId,
        int consecutiveDeviationCount,
        DateTimeOffset? lastDeviationEventAt,
        DateTimeOffset? lastDeviationConfirmedAt,
        CancellationToken ct = default);
    Task<DriverAvailability?> GetDriverAvailabilityAsync(Guid factoryId, Guid driverId, CancellationToken ct = default);
    Task<IReadOnlyList<DriverLocation>> GetBookingLocationHistoryAsync(Guid factoryId, Guid bookingId, int take, CancellationToken ct = default);
    Task InsertLocationAndUpdateDriverAsync(
        DriverLocation location,
        bool updateDriverCurrentPosition,
        CancellationToken ct = default);
    Task AddRouteDeviationEventAsync(RouteDeviationEvent deviationEvent, CancellationToken ct = default);
}

public sealed class TrackingIngestionService
{
    private readonly ITrackingRepository _trackingRepo;
    private readonly IBookingRepository _bookings;
    private readonly IFactoryRepository _factories;
    private readonly IRouteRepository _routes;
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly IRoadNetworkSnapper _snapper;
    private readonly IEtaCalculatorService _etaCalculator;
    private readonly IRouteDeviationDetector _deviationDetector;
    private readonly BookingRoutingService _bookingRouting;
    private readonly ITrackingBroadcastThrottler _throttler;
    private readonly TrackingOptions _trackingOptions;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IRealtimeNotifier _notifier;
    private readonly IAuditLogger _audit;
    private readonly DriverTrackingPipelineService _pipeline;
    private readonly IOperationalAlertService? _alertService;

    public TrackingIngestionService(
        ITrackingRepository trackingRepo,
        IBookingRepository bookings,
        IFactoryRepository factories,
        IRouteRepository routes,
        IFactoryRoadGraphRepository roadGraphRepo,
        IRoadNetworkSnapper snapper,
        IEtaCalculatorService etaCalculator,
        IRouteDeviationDetector deviationDetector,
        BookingRoutingService bookingRouting,
        ITrackingBroadcastThrottler throttler,
        TrackingOptions trackingOptions,
        ICurrentFactoryContext context,
        IClock clock,
        IRealtimeNotifier notifier,
        IAuditLogger audit,
        DriverTrackingPipelineService? pipeline = null,
        IOperationalAlertService? alertService = null)
    {
        _trackingRepo = trackingRepo;
        _bookings = bookings;
        _factories = factories;
        _routes = routes;
        _roadGraphRepo = roadGraphRepo;
        _snapper = snapper;
        _etaCalculator = etaCalculator;
        _deviationDetector = deviationDetector;
        _bookingRouting = bookingRouting;
        _throttler = throttler;
        _trackingOptions = trackingOptions;
        _context = context;
        _clock = clock;
        _notifier = notifier;
        _audit = audit;
        _pipeline = pipeline ?? new DriverTrackingPipelineService(new KalmanGpsFilter2D(), new HmmMapMatcher());
        _alertService = alertService;
    }

    public async Task<BatchLocationSyncResponseDto> RecordBatchAsync(
        BatchLocationSyncRequestDto request,
        bool isOfflineSynced,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope || _context.ContextType != ContextType.DriverPortal || _context.DriverId is null)
            throw new AppDomainException("DRIVER_CONTEXT_REQUIRED", "An authorized driver device context is required.", 403);

        if (request.Points.Count > 500)
            throw new AppDomainException("BATCH_TOO_LARGE", "Maximum 500 GPS points per batch.", 400);

        var factoryId = _context.FactoryId;
        var driverId = _context.DriverId.Value;
        var now = _clock.UtcNow;
        var opts = _trackingOptions;

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct);
        var config = factory?.DispatchConfig;
        var staleThreshold = config?.StaleLocationThresholdSeconds ?? 30.0;
        var deviationThreshold = config?.RouteDeviationThresholdMeters ?? 25.0;
        var deviationConsecutivePoints = config?.RouteDeviationConsecutivePoints ?? 3;

        var driverAvail = await _trackingRepo.GetDriverAvailabilityAsync(factoryId, driverId, ct);
        if (driverAvail is null)
            throw new AppDomainException("DRIVER_NOT_ASSIGNED_TO_FACTORY", "Driver is not registered for this factory.", 403);

        var currentNewestKnownTimestamp = driverAvail.LastLocationAt;
        var seenInBatch = new HashSet<Guid>();
        var graph = await _roadGraphRepo.GetFactoryGraphAsync(factoryId, ct);

        var cachedBookings = new Dictionary<Guid, Booking?>();
        var cachedSessions = new Dictionary<Guid, TrackingSession?>();
        var cachedRoutes = new Dictionary<Guid, RouteDetailsDto?>();
        var latestPerBooking = new Dictionary<Guid, (DriverLocation Location, Booking Booking, TrackingSession? Session)>();

        int accepted = 0, duplicate = 0, rejected = 0;
        DateTimeOffset? latestBatchAcceptedTs = null;

        foreach (var point in request.Points.OrderBy(p => p.ClientTimestampUtc))
        {
            if (!IsValidPointInput(point, now, opts))
            {
                rejected++;
                continue;
            }

            var hasClientPointId = point.PointId != Guid.Empty;
            if (hasClientPointId && (!seenInBatch.Add(point.PointId) || await _trackingRepo.ClientPointExistsAsync(point.PointId, ct)))
            {
                duplicate++;
                continue;
            }

            Booking? booking = null;
            TrackingSession? session = null;
            Guid? previousEdgeId = null;

            if (point.BookingId.HasValue)
            {
                if (!cachedBookings.TryGetValue(point.BookingId.Value, out booking))
                {
                    booking = await _bookings.GetBookingByIdAsync(factoryId, point.BookingId.Value, ct);
                    cachedBookings[point.BookingId.Value] = booking;
                }

                if (booking is null || booking.AssignedDriverId != driverId)
                {
                    rejected++;
                    continue;
                }

                if (!cachedSessions.TryGetValue(booking.Id, out session))
                {
                    session = await _trackingRepo.GetOrCreateSessionAsync(factoryId, booking.Id, driverId, now, ct);
                    cachedSessions[booking.Id] = session;
                }

                var prevDbLoc = await _trackingRepo.GetLatestBookingLocationAsync(factoryId, booking.Id, ct);
                previousEdgeId = prevDbLoc?.MatchedEdgeId;
            }

            var entityTs = point.ClientTimestampUtc.ToUniversalTime();
            var isNewerThanCurrent = currentNewestKnownTimestamp is null || entityTs >= currentNewestKnownTimestamp.Value;

            var constraints = booking is not null
                ? new MheRoutingConstraints(booking.MheType.Code, MheDefaultSpeedMps: booking.MheType.DefaultSpeedMps)
                : new MheRoutingConstraints(null);

            var processed = _pipeline.ProcessPoint(
                factoryId,
                driverId,
                point.BookingId,
                graph,
                constraints,
                point.Latitude,
                point.Longitude,
                point.AccuracyMeters,
                point.SpeedMps,
                point.HeadingDeg,
                entityTs,
                advanceLiveState: isNewerThanCurrent,
                opts);

            // Preserve snapper fallback edge if HMM abstained on edge cases while graph is navigable
            var finalMatchedEdgeId = processed.MatchedEdgeId;
            if (!finalMatchedEdgeId.HasValue && graph.HasNavigableNetwork && opts.EnableHmmViterbiMapMatching == false)
            {
                var snap = _snapper.SnapToNetwork(
                    graph,
                    processed.FilteredLatitude,
                    processed.FilteredLongitude,
                    constraints,
                    new SnapOptions(
                        BaseMaxSnapDistanceMeters: 80.0,
                        MaxAccuracyPaddingMeters: 40.0,
                        AccuracyMeters: point.AccuracyMeters,
                        HeadingDegrees: processed.EffectiveHeadingDeg,
                        PreferredEdgeId: previousEdgeId,
                        RequireOutgoingConnectivity: false));

                if (snap.Succeeded)
                    finalMatchedEdgeId = snap.MatchedEdgeId;
            }

            var entity = new DriverLocation
            {
                FactoryId = factoryId,
                DriverId = driverId,
                BookingId = point.BookingId,
                TrackingSessionId = session?.Id,
                ClientPointId = hasClientPointId ? point.PointId : null,
                RawLatitude = point.Latitude,
                RawLongitude = point.Longitude,
                FilteredLatitude = processed.FilteredLatitude,
                FilteredLongitude = processed.FilteredLongitude,
                MatchedLatitude = processed.MatchedLatitude,
                MatchedLongitude = processed.MatchedLongitude,
                MatchedEdgeId = finalMatchedEdgeId,
                KalmanVelocityXMps = processed.KalmanVelocityXMps,
                KalmanVelocityYMps = processed.KalmanVelocityYMps,
                MapMatchConfidence = processed.MapMatchConfidence,
                ProcessingMode = processed.ProcessingMode,
                PipelineLatencyMs = processed.PipelineLatencyMs,
                AccuracyMeters = point.AccuracyMeters,
                SpeedMps = processed.EffectiveSpeedMps,
                HeadingDeg = processed.EffectiveHeadingDeg,
                IsOfflineSynced = isOfflineSynced,
                ClientTimestampUtc = entityTs,
                ReceivedAtUtc = now
            };

            await _trackingRepo.InsertLocationAndUpdateDriverAsync(entity, updateDriverCurrentPosition: isNewerThanCurrent, ct);

            MheMetrics.GpsPointsProcessed.Add(1);
            if (processed.PipelineLatencyMs >= 0)
            {
                MheMetrics.GpsPipelineLatencyMs.Record(processed.PipelineLatencyMs);
            }

            if (isNewerThanCurrent)
            {
                currentNewestKnownTimestamp = entityTs;
                latestBatchAcceptedTs = entityTs;
            }

            accepted++;

            // Track newest chronological update per booking for post-ingestion ETA, deviation, & SignalR evaluation
            if (booking is not null && isNewerThanCurrent)
            {
                latestPerBooking[booking.Id] = (entity, booking, session);
            }
        }

        // Evaluate live ETA, deviation hysteresis, recalculation, and SignalR broadcast on latest point per booking
        foreach (var (bookingId, item) in latestPerBooking)
        {
            var loc = item.Location;
            var booking = item.Booking;
            var session = item.Session;

            if (!cachedRoutes.TryGetValue(bookingId, out var activeRoute))
            {
                var activeEntity = await _routes.GetActiveRouteForBookingAsync(factoryId, bookingId, null, ct);
                activeRoute = activeEntity is null ? null : BookingRoutingService.ToDetailsDto(activeEntity);
                cachedRoutes[bookingId] = activeRoute;
            }

            var (effLat, effLon) = DriverTrackingPipelineService.ResolveEffectiveCoordinates(loc);
            var isStale = (now - loc.ClientTimestampUtc).TotalSeconds > staleThreshold;
            var deviationConfirmed = false;

            // Evaluate route deviation using Kalman-filtered & HMM-Viterbi matched position so single noisy GPS spikes never trigger false deviations
            if (!isStale && activeRoute is { IsAvailable: true } && session is not null && IsEnRouteStatus(booking.Status))
            {
                var devEval = _deviationDetector.Evaluate(new DeviationEvaluationInput(
                    activeRoute.Polyline,
                    effLat,
                    effLon,
                    loc.AccuracyMeters,
                    loc.ClientTimestampUtc,
                    deviationThreshold,
                    deviationConsecutivePoints,
                    session.ConsecutiveDeviationCount,
                    session.LastDeviationEventAt,
                    opts.RouteDeviationCooldownSeconds,
                    opts.MaxAccuracyForDeviationMeters));

                if (devEval.Evaluated)
                {
                    if (devEval.DeviationConfirmed)
                    {
                        deviationConfirmed = true;
                        session.ConsecutiveDeviationCount = 0;
                        session.LastDeviationEventAt = loc.ClientTimestampUtc;
                        session.LastDeviationConfirmedAt = now;

                        await _trackingRepo.UpdateSessionDeviationStateAsync(
                            session.Id,
                            0,
                            session.LastDeviationEventAt,
                            session.LastDeviationConfirmedAt,
                            ct);

                        var devEvt = new RouteDeviationEvent
                        {
                            FactoryId = factoryId,
                            BookingId = bookingId,
                            DriverId = driverId,
                            EventType = RouteDeviationEventType.OffRoute,
                            DeviationDistanceMeters = devEval.DeviationDistanceMeters,
                            Latitude = effLat,
                            Longitude = effLon,
                            MatchedEdgeId = loc.MatchedEdgeId,
                            DispatcherNotified = true,
                            DetectedAt = now
                        };
                        await _trackingRepo.AddRouteDeviationEventAsync(devEvt, ct);

                        var recalc = await _bookingRouting.TryRecalculateAfterDeviationAsync(
                            factoryId,
                            bookingId,
                            effLat,
                            effLon,
                            loc.MatchedEdgeId,
                            loc.HeadingDeg,
                            loc.AccuracyMeters,
                            ct);

                        RouteSummaryDto? newSummary = null;
                        if (recalc.IsSuccess)
                        {
                            activeRoute = recalc.Value;
                            cachedRoutes[bookingId] = activeRoute;
                            newSummary = new RouteSummaryDto(
                                activeRoute.LegType,
                                activeRoute.TotalDistanceMeters,
                                activeRoute.EstimatedDurationSeconds,
                                activeRoute.Polyline,
                                activeRoute.NodeIds,
                                true,
                                null,
                                activeRoute.RouteId,
                                activeRoute.EdgeIds,
                                activeRoute.StartNodeId,
                                activeRoute.DestinationNodeId,
                                activeRoute.AlgorithmIdentifier,
                                activeRoute.CalculatedAtUtc,
                                activeRoute.RouteStatus);
                        }

                        await _notifier.NotifyRouteDeviationDetectedAsync(
                            factoryId,
                            bookingId,
                            driverId,
                            new RouteDeviationDetectedDto(
                                bookingId,
                                factoryId,
                                driverId,
                                RouteDeviationEventType.OffRoute.ToSnakeUpper(),
                                devEval.DeviationDistanceMeters,
                                effLat,
                                effLon,
                                loc.MatchedEdgeId,
                                recalc.IsSuccess,
                                newSummary,
                                now),
                            ct);

                        await _audit.LogAsync(
                            factoryId,
                            ActorType.SystemWorker,
                            driverId.ToString(),
                            "ROUTE_DEVIATION_DETECTED",
                            "Booking",
                            bookingId.ToString(),
                            metadata: new { devEval.DeviationDistanceMeters, routeRecalculated = recalc.IsSuccess },
                            ct: ct);

                        MheMetrics.RouteDeviations.Add(1);
                        if (_alertService is not null)
                        {
                            await _alertService.RaiseOrIncrementAsync(
                                factoryId,
                                OperationalAlertType.RouteDeviation,
                                AlertSeverity.Warning,
                                $"DEV:{bookingId}",
                                $"Off-route deviation on {booking.BookingReference}",
                                $"Operator departed {devEval.DeviationDistanceMeters:F1}m from active corridor.",
                                bookingId,
                                driverId,
                                booking.AllocatedMheAssetId,
                                loc.MatchedEdgeId,
                                new { devEval.DeviationDistanceMeters, recalc.IsSuccess },
                                ct);
                        }
                    }
                    else
                    {
                        if (session.ConsecutiveDeviationCount != devEval.NewConsecutiveCount)
                        {
                            session.ConsecutiveDeviationCount = devEval.NewConsecutiveCount;
                            await _trackingRepo.UpdateSessionDeviationStateAsync(
                                session.Id,
                                devEval.NewConsecutiveCount,
                                session.LastDeviationEventAt,
                                session.LastDeviationConfirmedAt,
                                ct);
                        }
                    }
                }
            }

            var eta = _etaCalculator.CalculateEta(new EtaCalculationInput(
                activeRoute?.Polyline ?? Array.Empty<double[]>(),
                activeRoute?.EdgeIds ?? Array.Empty<Guid>(),
                activeRoute?.TotalDistanceMeters ?? 0,
                activeRoute?.EstimatedDurationSeconds ?? 0,
                activeRoute?.IsAvailable ?? false,
                graph.HasNavigableNetwork ? graph : null,
                effLat,
                effLon,
                loc.SpeedMps,
                loc.AccuracyMeters,
                booking.MheType.DefaultSpeedMps,
                loc.ClientTimestampUtc,
                now,
                staleThreshold,
                opts.PoorAccuracyWarningMeters,
                opts.UnreliableAccuracyCutoffMeters,
                opts.ArrivalProximityMeters));

            var shouldBroadcast = _throttler.ShouldBroadcast(
                bookingId,
                eta.EtaStatus,
                forceImmediate: deviationConfirmed || isOfflineSynced,
                utcNow: now,
                minIntervalSeconds: opts.MinBroadcastIntervalSeconds);

            if (shouldBroadcast)
            {
                await _notifier.NotifyDriverLocationUpdatedAsync(
                    factoryId,
                    bookingId,
                    new DriverLocationUpdatedDto(
                        bookingId,
                        driverId,
                        effLat,
                        effLon,
                        loc.MatchedEdgeId,
                        eta.RemainingDistanceMeters,
                        eta.EstimatedRemainingSeconds,
                        loc.ClientTimestampUtc,
                        isStale,
                        isOfflineSynced ? "RECONNECTED_SYNC" : "ONLINE",
                        loc.AccuracyMeters,
                        loc.SpeedMps,
                        loc.HeadingDeg,
                        eta.EstimatedArrivalAtUtc,
                        eta.EtaStatus,
                        eta.EtaConfidence,
                        activeRoute?.RouteId,
                        loc.RawLatitude,
                        loc.RawLongitude,
                        loc.FilteredLatitude,
                        loc.FilteredLongitude,
                        loc.MatchedLatitude,
                        loc.MatchedLongitude,
                        loc.MapMatchConfidence,
                        loc.ProcessingMode),
                    ct);
            }
        }

        return new BatchLocationSyncResponseDto(accepted, duplicate, rejected, latestBatchAcceptedTs);
    }

    public async Task<TrackingSnapshotDto> GetBookingTrackingSnapshotAsync(Guid bookingId, CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        if (_context.ContextType == ContextType.DriverPortal && booking.AssignedDriverId != _context.DriverId)
            throw new AppDomainException("TRACKING_ACCESS_DENIED", "Drivers may only view tracking for their own assigned bookings.", 403);

        if (booking.AssignedDriverId is null)
            throw new AppDomainException("DRIVER_NOT_ASSIGNED", "Booking does not have an assigned driver yet.", 409);

        var factory = await _factories.GetFactoryWithConfigAsync(_context.FactoryId, ct);
        var opts = _trackingOptions;
        var staleThreshold = factory?.DispatchConfig?.StaleLocationThresholdSeconds ?? 30.0;

        var latest = await _trackingRepo.GetLatestBookingLocationAsync(_context.FactoryId, bookingId, ct);
        var driverAvail = latest is null
            ? await _trackingRepo.GetDriverAvailabilityAsync(_context.FactoryId, booking.AssignedDriverId.Value, ct)
            : null;
        var session = await _trackingRepo.GetActiveSessionAsync(_context.FactoryId, bookingId, ct);

        var lat = latest is not null
            ? (latest.MatchedLatitude ?? latest.FilteredLatitude ?? latest.RawLatitude)
            : driverAvail?.CurrentLatitude;
        var lon = latest is not null
            ? (latest.MatchedLongitude ?? latest.FilteredLongitude ?? latest.RawLongitude)
            : driverAvail?.CurrentLongitude;
        var lastLocAt = latest?.ClientTimestampUtc ?? driverAvail?.LastLocationAt;

        var now = _clock.UtcNow;
        var isStale = lastLocAt is null || (now - lastLocAt.Value).TotalSeconds > staleThreshold;

        var activeRoute = await _routes.GetActiveRouteForBookingAsync(_context.FactoryId, bookingId, null, ct);
        var routeSummary = activeRoute is null
            ? new RouteSummaryDto("LEG_TO_PICKUP", 0, 0, [], [], false, "NO_VALID_ROUTE")
            : BookingRoutingService.ToSummaryDto(activeRoute);

        var graph = activeRoute is not null ? await _roadGraphRepo.GetFactoryGraphAsync(_context.FactoryId, ct) : null;

        var eta = _etaCalculator.CalculateEta(new EtaCalculationInput(
            routeSummary.Polyline,
            routeSummary.EdgeIds ?? Array.Empty<Guid>(),
            routeSummary.TotalDistanceMeters,
            routeSummary.EstimatedDurationSeconds,
            routeSummary.IsAvailable,
            graph,
            lat,
            lon,
            latest?.SpeedMps,
            latest?.AccuracyMeters,
            booking.MheType.DefaultSpeedMps,
            lastLocAt,
            now,
            staleThreshold,
            opts.PoorAccuracyWarningMeters,
            opts.UnreliableAccuracyCutoffMeters,
            opts.ArrivalProximityMeters));

        return new TrackingSnapshotDto(
            booking.Id,
            booking.AssignedDriverId.Value,
            booking.Status.ToSnakeUpper(),
            lat,
            lon,
            lastLocAt,
            isStale,
            lastLocAt is null ? "AWAITING_GPS" : (isStale ? "STALE" : "ONLINE"),
            routeSummary,
            latest?.AccuracyMeters,
            latest?.SpeedMps,
            latest?.HeadingDeg,
            eta.RemainingDistanceMeters,
            eta.EstimatedRemainingSeconds,
            eta.EstimatedArrivalAtUtc,
            eta.EtaStatus,
            eta.EtaConfidence,
            latest?.MatchedEdgeId,
            session?.ConsecutiveDeviationCount ?? 0,
            latest?.RawLatitude,
            latest?.RawLongitude,
            latest?.FilteredLatitude,
            latest?.FilteredLongitude,
            latest?.MatchedLatitude,
            latest?.MatchedLongitude,
            latest?.MapMatchConfidence,
            latest?.ProcessingMode ?? "RAW");
    }

    public async Task<IReadOnlyList<DriverLocationHistoryItemDto>> GetBookingTrackingHistoryAsync(
        Guid bookingId,
        int limit = 100,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var booking = await _bookings.GetBookingByIdAsync(_context.FactoryId, bookingId, ct)
            ?? throw new AppDomainException("BOOKING_NOT_FOUND", "Booking was not found in your authorized factory.", 404);

        if (_context.ContextType == ContextType.DriverPortal && booking.AssignedDriverId != _context.DriverId)
            throw new AppDomainException("TRACKING_ACCESS_DENIED", "Drivers may only view tracking history for their own assigned bookings.", 403);

        limit = Math.Clamp(limit, 1, 500);
        var points = await _trackingRepo.GetBookingLocationHistoryAsync(_context.FactoryId, bookingId, limit, ct);
        return points.Select(l => new DriverLocationHistoryItemDto(
            l.Id,
            l.ClientPointId,
            l.MatchedLatitude ?? l.FilteredLatitude ?? l.RawLatitude,
            l.MatchedLongitude ?? l.FilteredLongitude ?? l.RawLongitude,
            l.MatchedEdgeId,
            l.AccuracyMeters,
            l.SpeedMps,
            l.HeadingDeg,
            l.IsOfflineSynced,
            l.ClientTimestampUtc,
            l.ReceivedAtUtc,
            l.RawLatitude,
            l.RawLongitude,
            l.FilteredLatitude,
            l.FilteredLongitude,
            l.MatchedLatitude,
            l.MatchedLongitude,
            l.MapMatchConfidence,
            l.ProcessingMode)).ToList();
    }

    private static bool IsValidPointInput(RecordLocationRequestDto point, DateTimeOffset utcNow, TrackingOptions opts)
    {
        if (!GeoMath.IsValidCoordinate(point.Latitude, point.Longitude))
            return false;

        if (point.AccuracyMeters.HasValue
            && (!double.IsFinite(point.AccuracyMeters.Value) || point.AccuracyMeters.Value < 0 || point.AccuracyMeters.Value > opts.MaxAcceptedAccuracyMeters))
            return false;

        if (point.SpeedMps.HasValue
            && (!double.IsFinite(point.SpeedMps.Value) || point.SpeedMps.Value < 0 || point.SpeedMps.Value > 40.0))
            return false;

        if (point.HeadingDeg.HasValue
            && (!double.IsFinite(point.HeadingDeg.Value) || point.HeadingDeg.Value < 0 || point.HeadingDeg.Value > 360.0))
            return false;

        // Reject future spoof timestamps beyond small clock skew (2 minutes)
        if (point.ClientTimestampUtc.ToUniversalTime() > utcNow.AddMinutes(2))
            return false;

        return true;
    }

    private static bool IsEnRouteStatus(BookingStatus status) =>
        status is BookingStatus.Accepted
            or BookingStatus.EnRouteToPickup
            or BookingStatus.PickupVerified
            or BookingStatus.EnRouteToDestination;
}
