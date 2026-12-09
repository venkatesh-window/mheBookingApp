# Phase 5 Implementation Summary — A* Shortest Path Routing, Live GPS Tracking & ETA

## 1. Completed Scope

Phase 5 adds real, graph-backed **A* shortest-path routing**, **live GPS telemetry ingestion and SignalR streaming**, **GPS-to-road-network association**, **segment-weighted road ETA calculation**, **consecutive-sample route deviation detection with hysteresis and automatic recalculation**, and **persistent-marker Leaflet route visualization** across both independent Angular 19 portals.

---

## 2. Factory Road Graph Construction & Caching

- **Directed Weighted Graph (`MHE.Domain.Routing`)**:
  - `RoadGraphBuilder` validates active factory nodes (`IsActive`, valid WGS84 coordinates, matching `FactoryId`), discards self-loops and edges referencing missing/inactive nodes or non-positive metrics (`DistanceMeters <= 0` or `SpeedLimitMps <= 0`), deduplicates duplicate links (retaining lowest-distance valid edge), and builds per-node directed adjacency lists (`Dictionary<Guid, IReadOnlyList<DirectedRoadEdge>>`).
  - Bidirectional roads (`IsOneWay == false`) insert symmetric directed edges (`Start -> End` and `End -> Start`); one-way lanes insert `Start -> End` only.
- **Factory-Scoped Caching (`FactoryRoadGraphRepository`)**:
  - Normalized `RoadGraph` instances are cached in `IMemoryCache` per `FactoryId` (`roadgraph:{factoryId}`, 10-minute TTL) so route requests never re-scan database tables on every call.
  - Cache is automatically invalidated whenever `PATCH /api/v1/admin/road-edges/{edgeId}/status` changes road status or when `DataImportService` commits `FactoryRoadNodes` / `FactoryRoadEdges`.

---

## 3. A* Shortest-Path Engine & Heuristics (`AStarRoutingEngine`)

- **Core Search (`PriorityQueue<Guid, double>`)**:
  - Implements $f(n) = g(n) + h(n)$ with visited-state `closedSet`, exact cumulative `gScore`, and parent backtracking.
  - Uses a virtual goal vertex (`Guid.Empty`, $h = 0$) attached to snapped destination road nodes so mid-edge endpoints, exact-node endpoints, same-node starts ($0\,\text{m}$), and same-edge sub-segments resolve optimally on first pop.
- **Optimization Modes & Consistency**:
  - **`ShortestDistance`** (`ASTAR_HAVERSINE_V1`): $g(n)$ accumulates directed `DistanceMeters`; $h(n)$ uses geodesic Haversine distance (`GeoMath.HaversineMeters`), which is strictly $\le$ actual road path length and therefore admissible and consistent.
  - **`FastestTime`** (`ASTAR_TRAVEL_TIME_V1`): $g(n)$ accumulates $\text{DistanceMeters} / \min(\text{EdgeSpeedLimit}, \text{MheDefaultSpeed})$; $h(n)$ divides Haversine distance by the graph's global upper-bound speed (`MaxSpeedLimitMps`), ensuring travel-time estimates never overestimate remaining time.
- **Restriction Enforcement (`MheRoutingConstraints`)**:
  - Excludes edges where `RoadStatus != OPEN`, `IsRestrictedZone == true` (on edge or endpoint nodes), `RestrictedCorridor` without explicit MHE permission, disallowed `AllowedMheTypeCodes`, or exceeded `MaxWeightKg`, `MaxHeightMeters`, or `MaxWidthMeters`.
- **Explicit No-Route Contract**:
  - Returns explicit failure **`NO_VALID_ROUTE`** whenever the factory graph is empty, endpoints are off-network (`> 60m + accuracy padding`), disconnected, or blocked by restrictions. No synthetic straight-line route is ever substituted.

---

## 4. GPS-to-Road-Network Association (`RoadNetworkSnapper`)

- Snaps coordinates onto navigable open edges using local tangent-plane perpendicular projection (`GeoMath.ProjectPointToSegment`) within a default `60m` radius (plus up to `30m` bounded GPS accuracy padding).
- Evaluates edge traversability, dead-end outgoing connectivity priority (`bestConnected ?? bestAny`), direction-of-travel bearing alignment (`DriverHeadingDeg`), and edge continuity hysteresis (`PreferredEdgeId`) to minimize parallel-aisle jumping.
- Intentionally decoupled behind `IRoadNetworkSnapper` for future Phase 7 **Kalman filtering + HMM/Viterbi** map matching (neither Kalman filtering nor Viterbi DP is claimed active in Phase 5).

---

## 5. Booking Workflow Integration & Route Persistence (`BookingRoutingService`)

- **`routes` Schema Enhancement (Migration `Phase5RoutingAndTrackingEnhancements`)**:
  - Adds `start_node_id`, `destination_node_id`, `algorithm_identifier`, and `route_status` (`VALID`, `RECALCULATED`, `SUPERSEDED`) to `routes`, plus persisted consecutive deviation state (`consecutive_deviation_count`, `last_deviation_event_at`, `last_deviation_confirmed_at`) on `tracking_sessions`.
- **Driver-to-Pickup (`LEG_TO_PICKUP`)**: Automatically invoked in `AtomicBookingAcceptanceService.AcceptAsync` using the driver's real latest GPS fix, opening an active `TrackingSession`, persisting route `v1`, and embedding the route in both `AcceptBookingResponseDto` and the User SignalR `BookingAccepted` payload.
- **Pickup-to-Destination (`LEG_TO_DESTINATION`) Foundation**: Exposed via `POST /api/v1/routes/bookings/{bookingId}/calculate` and `/recalculate`, preserving superseded route versions (`IsActive = false, RouteStatus = SUPERSEDED`) for full audit history.

---

## 6. Live GPS Tracking, ETA & Route Deviation

- **Validated Ingestion (`TrackingIngestionService`)**:
  - Enforces `DRIVER_PORTAL` device ownership, coordinate bounds (`[-90..90]`, `[-180..180]`), non-negative bounded accuracy (`0..500m`), physical speed bounds (`0..40 m/s`), heading (`0..360`), clock-skew protection (`<= +2 min`), and unique `clientPointId` deduplication.
  - Preserves out-of-order/delayed historical GPS rows in `driver_locations` while only promoting chronologically newest fixes to `DriverAvailability`, live ETA, and SignalR broadcasts.
  - Supports both REST (`/api/v1/tracking/location`, `/api/v1/tracking/location/batch`) and SignalR WebSocket RPC (`DriverHub.SendDriverLocation`).
- **Configurable SignalR Throttling (`TrackingBroadcastThrottler`)**:
  - Prevents rapid sub-second GPS flood bursts (`Tracking:MinBroadcastIntervalSeconds = 1.0s` default) while bypassing throttling immediately on ETA state changes, confirmed deviations, or offline batch recovery syncs.
- **ETA Calculation (`EtaCalculatorService`)**:
  - Projects current GPS onto remaining A* polyline segments (`GeoMath.ComputePolylineProgress`) weighted by edge speed limits and conservative observed MHE speed blending.
  - Safely handles stationary drivers (`0 m/s` -> `STATIONARY / PROVISIONAL` without divide-by-zero), missing speed (`PROVISIONAL`), stale fixes (`STALE_LOCATION`, `EstimatedArrivalAtUtc = null`), poor GPS accuracy (`PROVISIONAL_LOW_ACCURACY`), arrival proximity (`ARRIVED`), and missing routes (`UNAVAILABLE`).
- **Route Deviation Detection (`RouteDeviationDetector`)**:
  - Applies factory threshold (`RouteDeviationThresholdMeters`, default `25m`) + bounded accuracy margin across `RouteDeviationConsecutivePoints` (`3` default) consecutive valid non-stale samples with `30s` hysteresis cooldown (`TrackingOptions.RouteDeviationCooldownSeconds`).
  - Ignores isolated GPS spikes and high-uncertainty readings (`> MaxAccuracyForDeviationMeters`), resets automatically when back on route, logs `RouteDeviationEvent`, runs safe A* recalculation, and broadcasts `RouteDeviationDetected` and `RouteUpdated` over SignalR.

---

## 7. Angular 19 Portal Updates

- **User Portal (`user-portal/`)**:
  - Upgraded `FactoryMapComponent` to use separated persistent Leaflet layers (`staticLayer`, `endpointsLayer`, `routeLayer`) and move a persistent `driverMarker` + heading indicator via `.setLatLng(...)` rather than wiping layers per GPS event.
  - Upgraded `LiveTrackingComponent` with meaningful live statuses, remaining road distance, ETA duration & clock arrival time, ETA confidence pill, SignalR `RouteUpdated` polyline swapping, `RouteDeviationDetected` banner, and manual route recalculation trigger.
- **Driver Portal (`driver-portal/`)**:
  - Upgraded `DriverMapComponent` cleanly with persistent marker reuse and `A* Route Active` / `NO_VALID_ROUTE` status bar.
  - Upgraded `ActiveTripComponent` to surface real browser geolocation permission denial (`PERMISSION_DENIED` / `UNAVAILABLE`) explicitly without fabricating coordinates, display remaining distance/ETA/waypoints, listen for `RouteUpdated` & `RouteDeviationDetected` over `/hubs/driver`, and trigger route recalculations.

---

## 8. Verified Build & Test Results

- **Backend (`.NET 10`, PostgreSQL 18.6 + EF Migrations)**:
  - `dotnet build MHE.sln --no-restore`: **0 errors** (2 non-fatal `NU1903` warnings on transitive `Microsoft.OpenApi 2.4.1`).
  - `MHE.UnitTests`: **35 / 35 passed** (covers all 12 A* scenarios, fastest-time vs shortest-distance, ETA edge cases, deviation hysteresis/recovery, road snapping hysteresis/restrictions, context tokens, imports, state machine).
  - `MHE.IntegrationTests`: **9 / 9 passed** against live ephemeral PostgreSQL 18.6 (including `Phase5RoutingAndTrackingIntegrationTests`: real road graph + A* accept route + GPS validation/ownership + SignalR location + `SendDriverLocation` + 3-point deviation/auto-recalculation/supersession + edge closure returning `422 NO_VALID_ROUTE` + chronological history + broadcast throttling).
- **User Portal (`user-portal/`)**: `npx ng build` exit **0**; `npx ng test --browsers=ChromeHeadless --watch=false` **5 / 5 passed**.
- **Driver Portal (`driver-portal/`)**: `npx ng build` exit **0**; `npx ng test --browsers=ChromeHeadless --watch=false` **9 / 9 passed**.

---

## 9. Missing Datasets & Remaining Work

- Real Caterpillar plant road node/edge GIS exports remain pending external provisioning (`shared/sample-templates/EXAMPLE_DO_NOT_USE_road_*.csv` documents exact required import schema). Production environments without imported road networks return explicit `NO_VALID_ROUTE`.
- **Phase 6** covers secure Pickup OTP generation/verification, OTP lockouts/rate limits, pickup arrival/verification transitions, `LEG_TO_DESTINATION` automated activation on pickup verification, and Drop Delivery verification.
- **Phase 7** covers Kalman GPS smoothing, HMM/Viterbi multi-epoch map matching, and unexpected-stop / moving-away delay intelligence.
