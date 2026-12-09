# Low-Level Design (LLD) — Caterpillar Industrial MHE System

## 1. Backend Solution Architecture (`backend/MHE.sln`)

```
backend/
├── MHE.Domain/
│   ├── Common/               # Entity base, AuditableEntity, Result/DomainError, Clock, GeoMath (Haversine, Bearing, SegmentProjection)
│   ├── Entities/             # Normalized domain entities (Factory, Booking, MheAsset, Driver, RoadNode, RoadEdge, DeliveryOtp, etc.)
│   ├── Enums/                # BookingStatus, BookingType, OperationalStatus, MheAvailabilityStatus, RoadStatus, ActorType, etc.
│   ├── StateMachine/         # BookingStateMachine (strict transition table & invariants)
│   ├── Routing/              # RoadGraph, AStarPathfinder, RouteResult, RouteConstraints (pure C#, zero I/O)
│   └── Tracking/             # KalmanGpsFilter2D, HmmViterbiMapMatcher, DeviationEvaluator (pure C#, zero I/O)
├── MHE.Application/
│   ├── Common/               # ICurrentFactoryContext, IUnitOfWork, IClock, IdempotencyService, AppExceptions
│   ├── Modules/
│   │   ├── Factories/        # FactoryService, FactoryLocationService, DispatchConfigService, DataImportService
│   │   ├── Mhe/              # MheCatalogService, MheAssetService
│   │   ├── Drivers/          # DriverService, AvailabilityService, QualificationService
│   │   ├── Bookings/         # BookingService, ScheduledCapacityValidator
│   │   ├── Dispatch/         # IDynamicDispatchEngine, DispatchNotificationService
│   │   ├── Assignment/       # IAtomicBookingAcceptanceService
│   │   ├── Routing/          # IFactoryRoadGraphProvider, RouteCalculationService, EtaCalculator
│   │   ├── Tracking/         # GpsIngestionService, OfflineBatchSyncService, TrackingStateService
│   │   ├── Otp/              # IOtpService (CSPRNG + HMAC-SHA256 + Rate Limit)
│   │   ├── Notifications/    # IRealtimeNotifier, NotificationService
│   │   ├── Delays/           # DelayAndDeviationService, IssueReportService
│   │   └── Audit/            # IAuditLogger
│   └── DTOs/                 # Strictly segregated User-facing, Driver-facing, Admin-facing & SignalR DTOs
├── MHE.Infrastructure/
│   ├── Persistence/          # MheDbContext (EF Core 10 + Npgsql + Global Factory Filters), Configurations, Migrations
│   ├── Repositories/         # SQL-optimized geospatial discovery & atomic FOR UPDATE acceptance repositories
│   ├── Redis/                # RedisTrackingCache, RedisDispatchCache, RedisRateLimiter (with resilient fallback)
│   ├── Security/             # HmacContextTokenService, ProvisioningService
│   ├── BackgroundJobs/       # DynamicDispatchWorker (13s), ScheduledBookingReleaseWorker, StaleTrackingMonitorWorker
│   ├── Realtime/             # SignalRBookingNotifier, HubGroupRegistry
│   └── Observability/        # OpenTelemetry setup, Serilog enrichers, CustomMeters
└── MHE.API/
    ├── Middleware/           # CorrelationIdMiddleware, FactoryContextAuthorizationMiddleware, IdempotencyMiddleware, ExceptionHandler
    ├── Controllers/          # Thin v1 REST controllers (Bookings, DriverOperations, Tracking, Factories, Import, Health)
    ├── Hubs/                 # BookingHub, DriverHub, TrackingHub (server-enforced group authorization)
    └── Program.cs
```

---

## 2. Core Algorithms & Low-Level Mechanics

### 2.1 Dynamic Radius-Based Driver Discovery (13-Second Interval)

#### Timing & Execution Model
- `FactoryDispatchConfigs` defaults:
  - `InitialRadiusMeters = 100`
  - `RadiusIncrementMeters = 100`
  - `ExpansionIntervalSeconds = 13`
  - `MaxRadiusMeters = <FactoryConfiguredMax>` (e.g., `1200`)
- When a booking enters `SEARCHING_FOR_DRIVER` at timestamp `T0`:
  1. `CurrentSearchRadiusMeters = InitialRadiusMeters` (`100`).
  2. `DispatchStartedAt = T0`, `NextRadiusExpansionAt = T0 + TimeSpan.FromSeconds(ExpansionIntervalSeconds)`.
  3. An immediate `Channel<Guid>` notification wakes `DynamicDispatchWorker` to execute the **`T = 0s`** sweep (`radius = 100m`) without waiting 13 seconds.
- `DynamicDispatchWorker` loops on a `PeriodicTimer(TimeSpan.FromSeconds(1))` (and wakes immediately when queued):
  1. Queries due bookings inside a DB transaction:
     ```sql
     SELECT id FROM bookings
     WHERE status = 'SEARCHING_FOR_DRIVER'
       AND next_radius_expansion_at <= NOW()
     ORDER BY next_radius_expansion_at
     FOR UPDATE SKIP LOCKED
     LIMIT 50;
     ```
  2. For each due booking:
     - Computes `nextRadius = currentRadius + config.RadiusIncrementMeters`.
     - If `nextRadius > config.MaxRadiusMeters`:
       - Transitions booking to `DRIVER_NOT_FOUND` (records `BookingStatusHistory`), emits `BookingStatusChanged` + `NoDriverFound` via SignalR, and terminates dispatch.
     - Otherwise:
       - Updates `current_search_radius_meters = nextRadius` and `next_radius_expansion_at = next_radius_expansion_at + INTERVAL '13 seconds'` (anchored to schedule to prevent cumulative drift!).
       - Executes the **7-Condition Geospatial Eligibility Query** inside PostgreSQL (excluding drivers already present in `booking_driver_notifications` for `(booking_id, dispatch_attempt_number)`).
       - Inserts newly notified rows into `booking_driver_notifications` (`ON CONFLICT DO NOTHING`) and sends `NewBookingRequest` exclusively to each newly notified driver's SignalR group.
       - Emits `DispatchProgressUpdated` to `booking:{bookingId}` with updated radius, total unique notified drivers, and next expansion timestamp.

#### Geospatial Eligibility Query (PostgreSQL / PostGIS + Indexed Fallback)
```sql
SELECT d.id AS driver_id,
       da.current_latitude,
       da.current_longitude,
       ST_Distance(
           da.geo_point,
           ST_SetSRID(ST_MakePoint(@pickupLon, @pickupLat), 4326)::geography
       ) AS distance_meters
FROM drivers d
JOIN driver_factory_assignments dfa
  ON dfa.driver_id = d.id AND dfa.factory_id = @factoryId AND dfa.is_active = true
JOIN driver_availability da
  ON da.driver_id = d.id AND da.factory_id = @factoryId
JOIN driver_qualifications dq
  ON dq.driver_id = d.id AND dq.factory_id = @factoryId AND dq.mhe_type_id = @mheTypeId
JOIN provisioned_contexts pc
  ON pc.driver_id = d.id AND pc.factory_id = @factoryId AND pc.context_type = 'DRIVER_PORTAL'
     AND pc.is_revoked = false AND (pc.expires_at IS NULL OR pc.expires_at > @utcNow)
WHERE d.is_active = true
  AND da.status = 'AVAILABLE'
  AND da.is_online = true
  AND da.current_booking_id IS NULL
  AND da.last_heartbeat_at >= @freshHeartbeatCutoff
  AND dq.is_active = true
  AND dq.valid_from <= @utcNow
  AND (dq.valid_until IS NULL OR dq.valid_until >= @utcNow)
  -- Condition 6: Geospatial radius inside DB (GiST index)
  AND ST_DWithin(
        da.geo_point,
        ST_SetSRID(ST_MakePoint(@pickupLon, @pickupLat), 4326)::geography,
        @currentRadiusMeters
      )
  -- Condition 7a: No scheduling overlap for driver
  AND NOT EXISTS (
      SELECT 1 FROM booking_assignments ba
      JOIN bookings b2 ON b2.id = ba.booking_id
      WHERE ba.driver_id = d.id
        AND ba.assignment_status = 'ACTIVE'
        AND b2.status NOT IN ('COMPLETED', 'CANCELLED', 'EXPIRED', 'FAILED', 'DRIVER_NOT_FOUND')
  )
  -- Condition 7b: Compatible operational available MHE exists in factory (either driver's checked-out compatible MHE or an unallocated pool asset)
  AND (
      EXISTS (
          SELECT 1 FROM mhe_assets ma
          WHERE ma.id = da.current_mhe_asset_id
            AND ma.factory_id = @factoryId
            AND ma.mhe_type_id = @mheTypeId
            AND ma.operational_status = 'OPERATIONAL'
            AND (ma.current_booking_id IS NULL)
            AND (@requiredCapacityKg IS NULL OR ma.capacity_kg >= @requiredCapacityKg)
      )
      OR EXISTS (
          SELECT 1 FROM mhe_assets ma
          WHERE ma.factory_id = @factoryId
            AND ma.mhe_type_id = @mheTypeId
            AND ma.operational_status = 'OPERATIONAL'
            AND ma.availability_status = 'AVAILABLE'
            AND ma.current_booking_id IS NULL
            AND (@requiredCapacityKg IS NULL OR ma.capacity_kg >= @requiredCapacityKg)
      )
  )
  -- Deduplication: Never re-send to previously notified/rejected driver in this dispatch attempt
  AND NOT EXISTS (
      SELECT 1 FROM booking_driver_notifications bdn
      WHERE bdn.booking_id = @bookingId
        AND bdn.dispatch_attempt_number = @attemptNumber
        AND bdn.driver_id = d.id
  )
ORDER BY distance_meters ASC;
```
*(When running on a local PostgreSQL instance without PostGIS installed, the repository executes an equivalent bounding-box pre-filter using `cos(lat)` + indexed `(factory_id, current_latitude, current_longitude)` and exact SQL Haversine `<= @currentRadiusMeters` inside PostgreSQL — still zero full-table loading into C# memory!)*

---

### 2.2 Atomic Driver Acceptance & MHE Asset Allocation

Inside `AtomicBookingAcceptanceService.AcceptAsync(factoryId, driverId, bookingId, idempotencyKey)`:
1. Begin PostgreSQL transaction (`ReadCommitted` + explicit row locks in strict canonical order):
   - **Lock 1 (`Bookings`)**:
     ```sql
     SELECT * FROM bookings WHERE id = @bookingId AND factory_id = @factoryId FOR UPDATE;
     ```
     Validate `Status == SEARCHING_FOR_DRIVER` (if already `ACCEPTED`, return `409 Conflict: BOOKING_ALREADY_ASSIGNED`).
   - **Lock 2 (`DriverAvailability`)**:
     ```sql
     SELECT * FROM driver_availability WHERE driver_id = @driverId AND factory_id = @factoryId FOR UPDATE;
     ```
     Validate `Status == AVAILABLE`, `IsOnline == true`, `CurrentBookingId == null`, and active qualification + notification record.
   - **Lock 3 (`MheAssets`)**:
     First check `DriverAvailability.CurrentMheAssetId` (`FOR UPDATE` if compatible & unallocated), else lock nearest/highest-priority eligible asset:
     ```sql
     SELECT * FROM mhe_assets
     WHERE factory_id = @factoryId
       AND mhe_type_id = @mheTypeId
       AND operational_status = 'OPERATIONAL'
       AND availability_status = 'AVAILABLE'
       AND current_booking_id IS NULL
       AND (@requiredCapacityKg IS NULL OR capacity_kg >= @requiredCapacityKg)
     ORDER BY id
     FOR UPDATE SKIP LOCKED
     LIMIT 1;
     ```
     If none available, rollback and return `409 Conflict: NO_COMPATIBLE_MHE_AVAILABLE`.
2. Mutate rows atomically:
   - `Booking.Status = ACCEPTED`, `AssignedDriverId = driverId`, `AllocatedMheAssetId = asset.Id`, `AcceptedAt = utcNow`, `NextRadiusExpansionAt = null`.
   - `MheAsset.AvailabilityStatus = ALLOCATED`, `MheAsset.CurrentBookingId = bookingId`.
   - `DriverAvailability.Status = ON_TRIP`, `DriverAvailability.CurrentBookingId = bookingId`, `DriverAvailability.CurrentMheAssetId = asset.Id`.
   - Insert `BookingAssignment (ACTIVE)`, `BookingStatusHistory (SEARCHING_FOR_DRIVER -> ACCEPTED)`.
   - Update `BookingDriverNotifications`: mark winning driver `ACCEPTED`, all other pending drivers `SUPERSEDED`.
3. Commit transaction.
4. Post-commit (or outbox-dispatched immediately):
   - Calculate initial A* route `Driver -> Pickup` (persisted in `Routes`).
   - Open `TrackingSession`.
   - Push `BookingAccepted` (containing real `asset.AssetNumber`, driver display name, ETA, driver GPS) to `booking:{bookingId}` (User Portal) and `BookingOfferClosed` to losing drivers.

---

### 2.3 A* Shortest-Path Routing Engine (`MHE.Domain.Routing`)

#### Graph Representation
- `RoadGraph` (immutable per-factory snapshot cached by `FactoryId`, invalidated on road import or edge status change):
  - `Nodes`: `Dictionary<Guid, RoadNode>` (`Lat`, `Lon`, `IsRestrictedZone`, `IsActive`).
  - `Adjacency`: `Dictionary<Guid, List<RoadEdge>>` built respecting `IsOneWay`:
    - If `edge.IsOneWay == true`: add directed edge `StartNodeId -> EndNodeId` only.
    - If `edge.IsOneWay == false`: add both `StartNodeId -> EndNodeId` and `EndNodeId -> StartNodeId`.
- **Edge Traversability Filter** (`IsTraversable(edge, mheConstraint)`):
  - `edge.RoadStatus == RoadStatus.OPEN`
  - Neither `edge.IsRestrictedZone` nor destination `node.IsRestrictedZone` unless MHE explicitly permitted
  - `edge.AllowedMheTypeCodes` empty OR contains `booking.MheType.Code`
  - `edge.MaxWeightKg == null || mheAsset.WeightKg <= edge.MaxWeightKg`
  - `edge.MaxHeightMeters == null || mheAsset.HeightMeters <= edge.MaxHeightMeters`
  - `edge.MaxWidthMeters == null || mheAsset.WidthMeters <= edge.MaxWidthMeters`

#### Snapping Arbitrary GPS Points to the Road Network (`IRoadNetworkSnapper` / `RoadNetworkSnapper`)
Given coordinate `P = (lat, lon)`:
1. Compute `effectiveMaxSnapMeters = baseMaxSnapRadius (60m) + min(accuracyMeters ?? 0, 30m)` so closed terminal docks (`~110m` across intersections) are not silently mis-snapped onto remote neighboring blocks.
2. Project `P` orthogonally onto each candidate traversable `OPEN` edge segment `(A, B)` in local tangent plane (`t in [0, 1]`), giving closest point `Q` and perpendicular snap distance `d(P, Q)`.
3. Score candidates using perpendicular distance, dead-end connectivity preference (`bestConnected ?? bestAny`), heading bearing alignment when moving, and edge continuity hysteresis (`PreferredEdgeId`) to prevent parallel-aisle flickering.
4. Create virtual start/goal connections from `Q` to `B` (cost `d(Q, B)`) and, if `!IsOneWay`, from `Q` to `A` (cost `d(Q, A)`), evaluating same-node (`0m`) and same-edge sub-segments directly.

#### A* Search & Admissibility (`AStarRoutingEngine`)
- Priority queue (`PriorityQueue<Guid, double>`) keyed by `f(n) = g(n) + h(n)` with virtual goal vertex (`Guid.Empty`, `h = 0`) attached to goal exit nodes:
  - `ShortestDistance` (`ASTAR_HAVERSINE_V1`): `g(n)` sums traversed edge `DistanceMeters`; `h(n)` uses `GeoMath.HaversineMeters(node[n].Lat, node[n].Lon, goal.Lat, goal.Lon)` — strictly admissible and consistent.
  - `FastestTime` (`ASTAR_TRAVEL_TIME_V1`): `g(n)` sums `DistanceMeters / min(SpeedLimitMps, MheDefaultSpeedMps)`; `h(n)` divides Haversine distance by `max(MaxGraphSpeedMps, MheDefaultSpeedMps)`.
- If open set empties without reaching goal: return `NO_VALID_ROUTE`. Never return a synthetic straight line!

#### Phase 5 Deterministic ETA & Deviation vs. Future Phase 7 Smoothing
- **Phase 5 ETA (`EtaCalculatorService`)**: Projects driver GPS onto remaining active A* route segments (`GeoMath.ComputePolylineProgress`), computes weighted travel duration using edge `SpeedLimitMps` and conservative observed speed blending, and handles stationary drivers, missing speed, stale GPS (`> StaleLocationThresholdSeconds`), low GPS accuracy, and arrival proximity without invalid predictions.
- **Phase 5 Route Deviation (`RouteDeviationDetector`)**: Tracks `TrackingSession.ConsecutiveDeviationCount` and `LastDeviationEventAt` across requests so isolated fluctuations and high-uncertainty GPS readings never trigger alerts; requires `RouteDeviationConsecutivePoints` (default `3`) consecutive confirmed samples beyond threshold + accuracy margin and respects cooldown hysteresis before logging `RouteDeviationEvent`, running A* recalculation, and emitting `RouteDeviationDetected` / `RouteUpdated`.
- **Phase 7 Planned Extension**: Adds `KalmanGpsFilter2D` and `HmmViterbiMapMatcher` behind `IRoadNetworkSnapper` and extends `RouteDeviationEventType` with `UNEXPECTED_STOP` / `MOVING_AWAY` checks.

---

### 2.4 Decoupled Tracking Intelligence: Kalman Filter + HMM/Viterbi + Deviation Detection

Strictly isolated in `MHE.Domain.Tracking` (never coupled inside `AStarPathfinder`):

#### Stage 1: 2D Constant-Velocity Kalman Filter (`KalmanGpsFilter2D`)
- Coordinates transformed from WGS84 `(lat, lon)` to local North/East tangent meters `(x, y)` relative to factory center `(lat0, lon0)`.
- State vector: $\mathbf{x}_k = [x,\ y,\ v_x,\ v_y]^T$.
- Prediction with elapsed seconds $\Delta t$:
  $$\mathbf{F} = \begin{bmatrix} 1 & 0 & \Delta t & 0 \\ 0 & 1 & 0 & \Delta t \\ 0 & 0 & 1 & 0 \\ 0 & 0 & 0 & 1 \end{bmatrix}$$
  $$\mathbf{x}_{k|k-1} = \mathbf{F}\mathbf{x}_{k-1}, \quad \mathbf{P}_{k|k-1} = \mathbf{F}\mathbf{P}_{k-1}\mathbf{F}^T + \mathbf{Q}(\Delta t, \sigma_{\text{accel}}^2)$$
- Measurement update with GPS fix $\mathbf{z}_k = [z_x,\ z_y]^T$, $\mathbf{H} = [I_2 \mid 0_2]$, and adaptive measurement noise $\mathbf{R}_k = \text{diag}(\sigma_{\text{gps}}^2, \sigma_{\text{gps}}^2)$ where $\sigma_{\text{gps}} = \max(3.0,\ \text{accuracyMeters})$:
  $$\mathbf{K}_k = \mathbf{P}_{k|k-1}\mathbf{H}^T(\mathbf{H}\mathbf{P}_{k|k-1}\mathbf{H}^T + \mathbf{R}_k)^{-1}$$
  $$\mathbf{x}_k = \mathbf{x}_{k|k-1} + \mathbf{K}_k(\mathbf{z}_k - \mathbf{H}\mathbf{x}_{k|k-1}), \quad \mathbf{P}_k = (\mathbf{I} - \mathbf{K}_k\mathbf{H})\mathbf{P}_{k|k-1}$$

#### Stage 2: HMM + Viterbi Map Matching (`HmmViterbiMapMatcher`)
- For sliding window of last `W` (default `8`) Kalman-filtered positions $z_1, \dots, z_W$:
  - Candidate states $S_t$: top `K=5` valid open edges within `40m` of $z_t$, with projected snapped point $x_{t,i}$.
  - **Emission log-probability**:
    $$\log P(z_t \mid s_i) = -\frac{1}{2}\left(\frac{\|z_t - x_{t,i}\|}{\sigma_z}\right)^2, \quad \sigma_z = 8.0\text{ m}$$
  - **Transition log-probability** between $s_{t-1, i}$ and $s_{t, j}$:
    $$\Delta = \left|\ \text{RoadShortestDist}(x_{t-1,i} \to x_{t,j}) - \|z_t - z_{t-1}\|\ \right|$$
    $$\log P(s_{t,j} \mid s_{t-1,i}) = -\frac{\Delta}{\beta}, \quad \beta = 10.0\text{ m}$$
    (unreachable transitions receive `-Infinity`).
  - Viterbi DP selects the highest-probability valid road-edge sequence, producing the snapped edge `MatchedEdgeId`.

#### Stage 3: Delay & Wrong-Route Hysteresis
- Compute `deviationMeters = PerpendicularDistance(ViterbiSnappedPoint, ActiveAStarRouteEdges)`.
- Trigger `RouteDeviationEvent` **only** when `deviationMeters > config.RouteDeviationThresholdMeters` (default `25m`) for `config.RouteDeviationConsecutivePoints` (default `3`) consecutive valid samples (preventing single-ping GPS spike false alerts!).
- Trigger `UNEXPECTED_STOP` if filtered speed `< 0.25 m/s` continuously for `> StopThresholdSeconds` while `EN_ROUTE_*` and distance to target `> 15m`.
- Trigger `MOVING_AWAY` if remaining A* route distance increases by `> 20m` across `3` consecutive updates.
- Trigger `DriverDelayed` if `UtcNow + RemainingEtaSeconds > PlannedArrivalAt + config.DelayThresholdSeconds`.

---

### 2.5 Pickup OTP Security Architecture (`OtpService`)
1. Trigger: `ARRIVED_AT_PICKUP` -> generate 6-digit numeric OTP using `RandomNumberGenerator.GetInt32(100000, 1000000)`.
2. Generate 16-byte random `OtpSalt`; compute `OtpHash = HMAC-SHA256(ServerOtpPepper + OtpSalt, otpPlaintext)`. Persist ONLY `(OtpSalt, OtpHash, ExpiresAt, MaxAttempts = 5)`.
3. Return `OtpPlaintext` ONLY in User-Portal `OtpGeneratedForUser` SignalR event and `GET /api/v1/bookings/{id}` (when `ContextType == USER_PORTAL`). Driver DTOs **never** include `OtpPlaintext`.
4. Verification (`POST /api/v1/driver/bookings/{id}/verify-otp`):
   - Check Redis/DB sliding-window rate limit (max 5 verification tries / 60s).
   - Check `!otp.IsLocked`, `otp.ConsumedAt == null`, `utcNow <= otp.ExpiresAt`.
   - Compare hash via `CryptographicOperations.FixedTimeEquals`.
   - If mismatch: `AttemptCount++`, if `AttemptCount >= MaxAttempts` set `IsLocked = true`, audit log failure.
   - If match: set `ConsumedAt = utcNow`, insert `DeliveryVerifications (PICKUP)`, transition booking `OTP_PENDING -> PICKUP_VERIFIED -> EN_ROUTE_TO_DESTINATION`, calculate Pickup->Drop A* route!

---

## 3. Frontend Architecture (Two Independent Angular 19 SPAs)

### 3.1 `user-portal/` (Angular 19 Standalone + Signals)
```
user-portal/src/app/
├── core/
│   ├── auth/          # FactoryContextStore, FactoryContextInterceptor (attaches provisioned token)
│   ├── api/           # Typed REST services (BookingApi, FactoryApi, MheApi, TrackingApi, ReportApi)
│   ├── realtime/      # UserSignalRService (SignalR client -> exposes Signals for booking updates, ETA, OTP)
│   └── models/        # User-facing DTO interfaces
├── features/
│   ├── home-booking/  # Interactive Leaflet factory map, searchable station picker, MHE cards, immediate/scheduled form
│   ├── dispatch-search/ # 13s radius ring animation, notified drivers counter, retry/cancel actions
│   ├── live-tracking/ # Real-time driver marker, A* polyline, ETA card, OTP display card, delay/deviation alert banner, report issue modal, delivery confirmation modal
│   └── history/       # Recent factory bookings list
└── shared/            # Industrial header, connectivity badge, assignment popup, delivery success popup
```

### 3.2 `driver-portal/` (Angular 19 Standalone + Signals + Offline IndexedDB)
```
driver-portal/src/app/
├── core/
│   ├── auth/          # DriverContextStore, DriverContextInterceptor (provisioned device + driver context)
│   ├── api/           # DriverOperationsApi, TrackingApi, ReportApi
│   ├── realtime/      # DriverSignalRService (NewBookingRequest queue, OfferClosed, auto-reconnect)
│   ├── offline/       # IndexedDbGpsQueueService, NetworkMonitorService, BatchSyncOrchestrator
│   └── models/        # Driver-facing DTOs (strictly excludes plaintext OTP)
├── features/
│   ├── driver-home/   # Availability toggle, online/offline/buffer badge, assigned MHE card, incoming requests feed, past trips
│   └── active-trip/   # Turn-by-turn A* navigation map, distance/ETA, Arrived at Pickup, OTP entry keypad, Delivered button, Blocker/Safety report sheet
└── shared/            # Touch-optimized industrial shell, offline sync banner, alert toasts
```
