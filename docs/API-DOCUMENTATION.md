# API & Real-Time SignalR Contract Specification (v1)

## 1. Security, Headers & Conventions

### 1.1 Context Authentication (No Login Screen)
Every protected REST request must include:
```http
Authorization: Bearer <SignedProvisionedContextToken>
```
Every SignalR connection must supply `access_token` in SignalR WebSocket/negotiate options (`IHubContext` / `JwtBearer` or custom token handler).

The backend resolves `ICurrentFactoryContext`:
- `FactoryId` (UUID, authoritative — client-supplied `factoryId` overrides are rejected with `403 Forbidden`)
- `ContextType` (`USER_PORTAL` | `DRIVER_PORTAL` | `FACTORY_ADMIN`)
- `DriverId` (present only when `ContextType == DRIVER_PORTAL`)
- `ProvisionedContextId`

### 1.2 Standard Request & Error Conventions
- **Idempotency**: Critical mutations (`POST /bookings`, `/accept`, `/verify-otp`, `/deliver`, `/tracking/locations/batch`) accept header `Idempotency-Key: <uuid>`. Replays with identical body return cached response; conflicting payloads return `409 Conflict`.
- **Error Format**: RFC 7807 `application/problem+json` with `errorCode`, `traceId`, and `errors` dictionary for validation failures.

---

## 2. User Portal REST Endpoints (`USER_PORTAL` Context)

### 2.1 Factory Context & Map Locations
- **`GET /api/v1/factory/context`**
  - Returns authorized factory metadata (`id`, `code`, `name`, `centerLatitude`, `centerLongitude`, `geofenceRadiusMeters`, `geofencePolygonGeoJson`, dispatch parameters, `requireEmployeeDeliveryConfirmation`).
- **`GET /api/v1/factory/locations?search={q}&role={PICKUP|DROP}`**
  - Returns active locations belonging strictly to `ICurrentFactoryContext.FactoryId`.

### 2.2 MHE Catalog (Database-Driven)
- **`GET /api/v1/mhe/types`**
  - Response `200 OK`:
    ```json
    [
      {
        "id": "b6d1...",
        "code": "FORKLIFT_3T",
        "name": "Counterbalance Forklift (3T)",
        "description": "Indoor/Outdoor electric pallet & skid handling",
        "minCapacityKg": 1500,
        "maxCapacityKg": 3000,
        "iconKey": "forklift",
        "specs": { "mastHeightMeters": 4.8, "powerSource": "Electric" },
        "totalOperationalUnits": 12,
        "currentlyAvailableUnits": 5
      }
    ]
    ```
  - **Rule**: Specific `assetNumber` values are **never** exposed before driver acceptance.

### 2.3 Bookings
- **`POST /api/v1/bookings`**
  - Request:
    ```json
    {
      "mheTypeId": "uuid",
      "requiredCapacityKg": 2500,
      "bookingType": "IMMEDIATE",
      "scheduledStartAt": null,
      "estimatedDurationMinutes": 30,
      "requestedStationLabel": "Line-4 Assembly Console",
      "pickup": { "factoryLocationId": "uuid-or-null", "label": "Receiving Dock B", "latitude": 0.0, "longitude": 0.0 },
      "drop": { "factoryLocationId": "uuid-or-null", "label": "Bay 12 Welding", "latitude": 0.0, "longitude": 0.0 }
    }
    ```
  - Validates: factory geofence, valid pickup != drop, active `MheTypeId`, scheduled slot capacity (if `SCHEDULED`), road-network reachability sanity check.
  - Response `201 Created`:
    ```json
    {
      "bookingId": "uuid",
      "bookingReference": "CAT-20261204-0041",
      "status": "SEARCHING_FOR_DRIVER",
      "currentSearchRadiusMeters": 100,
      "expansionIntervalSeconds": 13,
      "nextRadiusExpansionAt": "2026-12-04T09:10:13Z",
      "eligibleDriversNotified": 2
    }
    ```
- **`GET /api/v1/bookings/{bookingId}`**
  - Enforces `booking.FactoryId == current.FactoryId`.
  - Returns booking summary, assigned driver & `allocatedMheAssetNumber` (when `>= ACCEPTED`), active A* route polyline + ETA, and `pickupOtp` **ONLY** when `ContextType == USER_PORTAL` and `status == OTP_PENDING`.
- **`GET /api/v1/bookings?status={optional}&page=1&pageSize=20`**
  - Lists recent bookings strictly for the authorized factory.
- **`POST /api/v1/bookings/{bookingId}/retry`**
  - Valid only from `DRIVER_NOT_FOUND` or `EXPIRED`; restarts radius expansion from `InitialRadiusMeters`.
- **`POST /api/v1/bookings/{bookingId}/cancel`**
  - Request: `{ "reason": "Part delivery postponed" }`
  - Allowed prior to `PICKUP_VERIFIED`.
- **`POST /api/v1/bookings/{bookingId}/confirm-delivery`**
  - Used when factory `requireEmployeeDeliveryConfirmation == true` and status is `ARRIVED_AT_DESTINATION`.
- **`POST /api/v1/bookings/{bookingId}/reports`**
  - Request: `{ "category": "DRIVER_LATE | WRONG_ROUTE | NOT_MOVING | OTHER", "description": "..." }`

---

## 3. Driver Portal REST Endpoints (`DRIVER_PORTAL` Context)

### 3.1 Driver State & Incoming Requests
- **`GET /api/v1/driver/profile`**
  - Returns driver identity, authorized `factoryId`, availability status, online state, currently checked-out/assigned `MheAsset` details (`assetNumber`, `capacityKg`, `operationalStatus`), active booking (if any), and recent past assignments.
- **`PUT /api/v1/driver/availability`**
  - Request: `{ "status": "AVAILABLE | OFFLINE | ON_BREAK", "latitude": 0.0, "longitude": 0.0 }`
- **`GET /api/v1/driver/requests/pending`**
  - Returns unresponded active offers notified to this driver within their authorized factory.

### 3.2 Atomic Booking Acceptance & Execution
- **`POST /api/v1/driver/bookings/{bookingId}/accept`** (`Idempotency-Key` supported)
  - Executes atomic `FOR UPDATE` PostgreSQL transaction locking `Booking`, `DriverAvailability`, and compatible `MheAsset`.
  - Response `200 OK`:
    ```json
    {
      "bookingId": "uuid",
      "bookingReference": "CAT-20261204-0041",
      "status": "ACCEPTED",
      "allocatedMheAsset": {
        "id": "uuid",
        "assetNumber": "CAT-FL-014",
        "mheTypeName": "Counterbalance Forklift (3T)",
        "capacityKg": 3000
      },
      "pickup": { "label": "Receiving Dock B", "latitude": 0.0, "longitude": 0.0 },
      "drop": { "label": "Bay 12 Welding", "latitude": 0.0, "longitude": 0.0 },
      "routeToPickup": {
        "legType": "LEG_TO_PICKUP",
        "totalDistanceMeters": 245.5,
        "estimatedDurationSeconds": 68,
        "polyline": [[0.0, 0.0], [0.0, 0.0]],
        "nodeIds": ["uuid"]
      }
    }
    ```
  - Error `409 Conflict`: `BOOKING_ALREADY_ASSIGNED` | `DRIVER_BUSY` | `NO_COMPATIBLE_MHE_AVAILABLE` | `NO_VALID_ROUTE`.
- **`POST /api/v1/driver/bookings/{bookingId}/reject`**
  - Request: `{ "reason": "Low battery / shift ending" }`
- **`POST /api/v1/driver/bookings/{bookingId}/start-pickup-route`**
  - Transitions `ACCEPTED -> EN_ROUTE_TO_PICKUP`.
- **`POST /api/v1/driver/bookings/{bookingId}/arrive-pickup`**
  - Request: `{ "latitude": 0.0, "longitude": 0.0 }`
  - Logs `ARRIVED_AT_PICKUP`, creates hashed OTP, transitions to `OTP_PENDING`.
  - **Security invariant**: Response contains `status: "OTP_PENDING"`, `otpExpiresAt`, and **NO OTP field**.
- **`POST /api/v1/driver/bookings/{bookingId}/verify-otp`**
  - Request: `{ "otp": "482910" }`
  - On valid match: consumes OTP, verifies pickup, computes Pickup->Drop A* route, transitions to `EN_ROUTE_TO_DESTINATION`, returns route + ETA.
  - Errors: `400/422` (`OTP_INVALID`, `OTP_EXPIRED`, `OTP_LOCKED`), `429` (`RATE_LIMIT_EXCEEDED`).
- **`POST /api/v1/driver/bookings/{bookingId}/arrive-destination`**
  - Marks `ARRIVED_AT_DESTINATION` (requires `PickupVerifiedAt != null`).
- **`POST /api/v1/driver/bookings/{bookingId}/deliver`**
  - Request: `{ "latitude": 0.0, "longitude": 0.0, "notes": "Placed in staging lane" }`
  - Validates `PickupVerifiedAt != null`. Completes booking (or awaits employee confirmation per factory config).
- **`POST /api/v1/driver/bookings/{bookingId}/reports`**
  - Request: `{ "category": "ROAD_BLOCKED | DESTINATION_INACCESSIBLE | EQUIPMENT_ISSUE | SAFETY_ISSUE | OTHER_DELAY", "description": "...", "edgeId": "optional-uuid" }`

---

## 4. Routing, Tracking & Offline Batch Synchronization

### 4.1 A* Routing Endpoints (`RoutesController`)
- **`GET /api/v1/routes/bookings/{bookingId}/active`** (`USER_PORTAL`, assigned `DRIVER_PORTAL`, or `FACTORY_ADMIN`)
  - Returns the active persisted `RouteDetailsDto` (`routeId`, `routeVersion`, `startNodeId`, `destinationNodeId`, `nodeIds`, `edgeIds`, `polyline`, `totalDistanceMeters`, `estimatedDurationSeconds`, `algorithmIdentifier`, `routeStatus`, `isAvailable`), or `isAvailable: false, unavailableReason: "NO_VALID_ROUTE"` when no route has been computed.
- **`POST /api/v1/routes/bookings/{bookingId}/calculate`**
  - Runs backend A* shortest-path calculation (`ShortestDistance` / `FastestTime`), validates factory isolation and MHE clearance constraints, persists active route version, and broadcasts `RouteUpdated`. Returns `422 NO_VALID_ROUTE` when no path exists.
- **`POST /api/v1/routes/bookings/{bookingId}/recalculate`**
  - Recalculates from current valid GPS position (or pickup/explicit node), supersedes active leg route (`SUPERSEDED` while retaining history), increments `routeVersion`, persists new route, and broadcasts `RouteUpdated`.
- **`GET /api/v1/routes/{routeId}`**
  - Returns a specific route by ID within the caller's authorized factory (assigned driver checked for `DRIVER_PORTAL`).

### 4.2 GPS Telemetry Endpoints (`TrackingController`)
- **`POST /api/v1/tracking/location`** *(alias: `/api/v1/tracking/locations`)* (`DRIVER_PORTAL`)
  - Accepts single `RecordLocationRequestDto` (`pointId`, optional `bookingId`, `latitude`, `longitude`, `accuracyMeters`, `speedMps`, `headingDeg`, `clientTimestampUtc`).
  - Validates coordinates, accuracy/speed/heading ranges, driver-booking ownership, deduplicates `pointId`, associates position with navigable road edge (`matchedEdgeId`), computes ETA & route deviation hysteresis, and broadcasts throttled `DriverLocationUpdated` over SignalR.
- **`POST /api/v1/tracking/location/batch`** *(alias: `/api/v1/tracking/locations/batch`)* (`DRIVER_PORTAL`, `Idempotency-Key`)
  - Accepts up to `500` chronologically ordered offline buffered fixes; preserves historical rows even when out-of-order, deduplicates on `pointId`, evaluates ETA/deviation/throttling on latest chronological point per booking, and returns `{ acceptedCount, duplicateCount, rejectedCount, latestAcceptedTimestampUtc }`.
- **`GET /api/v1/tracking/bookings/{bookingId}/latest`** *(alias: `/api/v1/tracking/bookings/{bookingId}`)* (`USER_PORTAL` or assigned `DRIVER_PORTAL`)
  - Returns `TrackingSnapshotDto` including latest driver GPS, `accuracyMeters`, `speedMps`, `headingDeg`, `matchedEdgeId`, active A* `RouteSummaryDto`, `remainingDistanceMeters`, `etaSeconds`, `estimatedArrivalAtUtc`, `etaStatus`, `etaConfidence`, `lastLocationAtUtc`, `isStale`, and `consecutiveDeviationCount`.
- **`GET /api/v1/tracking/bookings/{bookingId}/history?limit=100`** (`USER_PORTAL` or assigned `DRIVER_PORTAL`)
  - Returns chronological GPS location history (`DriverLocationHistoryItemDto[]`) up to `500` points.

---

## 5. Factory Data Import & Administration Endpoints (`FACTORY_ADMIN` / Operations Console)

### 5.1 Bulk Import & Provisioning (`AdminController` — `SUPER_ADMIN` / `FACTORY_ADMIN`)
All import endpoints accept `multipart/form-data` (CSV) or `application/json` with `?dryRun=true|false`:
- **`POST /api/v1/admin/import/factory-locations`** — validates unique location codes within factory, valid coordinates inside factory geofence.
- **`POST /api/v1/admin/import/road-network`** — validates nodes, edge endpoints exist inside same factory, `distanceMeters > 0`, `speedLimitMps > 0`, no self-loops.
- **`POST /api/v1/admin/import/mhe-inventory`** — validates unique `assetNumber`, valid `mheTypeCode`, `capacityKg > 0`, consistent `operationalStatus`/`availabilityStatus`.
- **`POST /api/v1/admin/import/drivers`** — validates driver codes, factory assignments, qualification MHE type codes & valid date ranges.
- **`PUT /api/v1/admin/factory/dispatch-config`** and **`PUT /api/v1/admin/factories/{factoryId}/dispatch-config`** — updates dispatch radii/intervals, OTP TTL/cooldown/lockout, pickup/delivery geofences, delay/deviation thresholds, and `requireEmployeeDeliveryConfirmation`.
- **`PATCH /api/v1/admin/road-edges/{edgeId}/status`** — updates edge `roadStatus` (`OPEN | CLOSED | MAINTENANCE | BLOCKED`) and invalidates factory road graph cache.
- **`POST /api/v1/admin/provisioning/contexts`** — provisions signed `USER_PORTAL`, `DRIVER_PORTAL`, or role-scoped `FACTORY_ADMIN` (`SUPER_ADMIN | FACTORY_ADMIN | DISPATCH_OPERATOR | FLEET_MANAGER | READ_ONLY_AUDITOR`) context tokens.
- **`DELETE /api/v1/admin/provisioning/contexts/{contextId}`** — revokes an active provisioned token immediately.
- **`GET /api/v1/admin/provisioning/contexts`** — lists provisioned context token metadata (never returns raw secret tokens).

### 5.2 Operations Dashboard, Alerts, Master CRUD, Analytics & Health (`AdminOperationsController`)
- **`GET /api/v1/admin/dashboard`** *(all 5 admin roles)* — live factory summary counts (active/completed/searching bookings, fleet utilization, online drivers, alert counts, average GPS pipeline latency).
- **`GET /api/v1/admin/operations/live`** *(all 5 admin roles)* — full floor operations snapshot (`locations`, `roadNodes`, `roadEdges`, `activeOperators` with Kalman/HMM confidence, `activeBookings`, `openAlerts`).
- **`GET /api/v1/admin/alerts?status=&severity=&alertType=&page=&pageSize=`** *(all 5 admin roles)* — lists deduplicated operational alerts.
- **`POST /api/v1/admin/alerts/{alertId}/acknowledge | assign | resolve`** *(`SUPER_ADMIN`, `FACTORY_ADMIN`, `DISPATCH_OPERATOR`)* — alert workflow actions; returns `403 INSUFFICIENT_ADMIN_ROLE` for `READ_ONLY_AUDITOR` or `FLEET_MANAGER`.
- **`GET /api/v1/admin/reports/analytics?fromUtc=&toUtc=`** and **`GET /api/v1/admin/reports/export.csv`** *(all 5 admin roles)* — real-DB utilization formula report (`Assigned Operating Seconds / Available Window Seconds`), driver trip metrics, and CSV download.
- **`GET /api/v1/admin/audit-logs`** *(all 5 admin roles)* — filtered immutable audit trail queries.
- **`GET /api/v1/admin/system/health-metrics`** *(all 5 admin roles)* — live PostgreSQL probe latency (ms), PostGIS capability flag, Redis flag, active tracking sessions, open alerts, uptime.
- **`GET | POST | PUT /api/v1/admin/factories`** — create/update restricted to `SUPER_ADMIN` (`PUT` also permits `FACTORY_ADMIN` for own factory); `GET` permitted to all admin roles.
- **Fleet & Network CRUD**: `/api/v1/admin/mhe/types`, `/api/v1/admin/mhe/assets`, `PATCH /api/v1/admin/mhe/assets/{assetId}/status` (blocks switching active-booking assets to `MAINTENANCE` with `409`), `/api/v1/admin/drivers`, `/api/v1/admin/drivers/{driverId}/qualifications`, `/api/v1/admin/locations`, `/api/v1/admin/road-network`, `/api/v1/admin/road-nodes`, `/api/v1/admin/road-edges`, and **`GET /api/v1/admin/road-network/validate`** (detects disconnected/dead-end road nodes and off-network bays/docks).

---

## 6. SignalR Hubs & Real-Time Events

### 6.1 Hub Endpoints & Server-Authorized Group Membership
| Hub Path | Authorized Context | Server-Managed Groups | Client-Callable Methods |
| :--- | :--- | :--- | :--- |
| `/hubs/booking` | `USER_PORTAL` | `booking:{bookingId}` (verified `booking.FactoryId == context.FactoryId`) | `SubscribeBooking(bookingId)`, `UnsubscribeBooking(bookingId)` |
| `/hubs/driver` | `DRIVER_PORTAL` | `driver:{driverId}` (pinned strictly to `context.DriverId`, ignores arbitrary driverIds!) | `Heartbeat()`, `SendDriverLocation(dto)` |
| `/hubs/tracking` | `USER_PORTAL` / `DRIVER_PORTAL` / `FACTORY_ADMIN` | `tracking:{bookingId}`, `dispatcher:{factoryId}` (admin only) | `SubscribeTracking(bookingId)` |

### 6.2 Mandatory Server-to-Client Events
| Event Name | Recipient Group | Key Payload Fields |
| :--- | :--- | :--- |
| `NewBookingRequest` | `driver:{driverId}` | `bookingId`, `bookingReference`, `mheTypeName`, `requiredCapacityKg`, `pickup`, `drop`, `distanceToPickupMeters`, `requestedAtUtc`, `currentRadiusMeters` |
| `DispatchProgressUpdated` | `booking:{bookingId}` | `bookingId`, `currentRadiusMeters`, `maxRadiusMeters`, `notifiedDriversCount`, `nextExpansionAtUtc` |
| `BookingOfferClosed` | losing `driver:{driverId}` | `bookingId`, `reason` (`ACCEPTED_BY_OTHER` \| `CANCELLED` \| `EXPIRED`) |
| `BookingAccepted` | `booking:{bookingId}` | `bookingId`, `driverId`, `driverName`, `mheTypeName`, `allocatedMheAssetNumber`, `etaSeconds`, `driverLatitude`, `driverLongitude`, `routeToPickup` |
| `BookingRejected` | `dispatcher:{factoryId}` / audit | `bookingId`, `driverId`, `reason`, `rejectedAtUtc` |
| `NoDriverFound` | `booking:{bookingId}` | `bookingId`, `finalRadiusMeters`, `retryAllowed` |
| `BookingStatusChanged` | `booking:{bookingId}` & `driver:{driverId}` | `bookingId`, `previousStatus`, `newStatus`, `occurredAtUtc`, `reason` |
| `OtpGeneratedForUser` | `booking:{bookingId}` (**User ONLY**) | `bookingId`, `otpCode`, `expiresAtUtc` *(never sent to DriverHub!)* |
| `PickupVerified` | `booking:{bookingId}` & `driver:{driverId}` | `bookingId`, `verifiedAtUtc`, `routeToDestination`, `etaSeconds` |
| `DriverLocationUpdated` | `tracking:{bookingId}`, `booking:{bookingId}` & `driver:{driverId}` | `bookingId`, `latitude`, `longitude`, `accuracyMeters`, `speedMps`, `headingDeg`, `matchedEdgeId`, `remainingDistanceMeters`, `etaSeconds`, `estimatedArrivalAtUtc`, `etaStatus`, `etaConfidence`, `activeRouteId`, `lastUpdatedAtUtc`, `isStale`, `connectivityStatus` |
| `RouteUpdated` | `booking:{bookingId}`, `tracking:{bookingId}` & `driver:{driverId}` | `bookingId`, `factoryId`, `route` (`RouteDetailsDto`), `triggerReason`, `occurredAtUtc` |
| `DriverDelayed` | `booking:{bookingId}` & `factory-dispatchers:{factoryId}` | `bookingId`, `expectedEtaSeconds`, `delaySeconds`, `detectedAtUtc` |
| `RouteDeviationDetected` | `booking:{bookingId}`, `tracking:{bookingId}`, `driver:{driverId}` & `factory-dispatchers:{factoryId}` | `bookingId`, `factoryId`, `driverId`, `eventType`, `deviationDistanceMeters`, `latitude`, `longitude`, `matchedEdgeId`, `routeRecalculated`, `newRoute`, `detectedAtUtc` |
| `DeliveryCompleted` | `booking:{bookingId}` & `driver:{driverId}` & `factory-dispatchers:{factoryId}` | `bookingId`, `bookingReference`, `mheAssetNumber`, `driverName`, `pickupVerifiedAtUtc`, `deliveredAtUtc`, `durationSeconds` |
| `OperationalAlertRaised` | `factory-dispatchers:{factoryId}` | `id`, `alertType`, `severity`, `status`, `deduplicationKey`, `title`, `message`, `occurrenceCount`, `firstOccurredAtUtc`, `lastOccurredAtUtc` |
| `OperationalAlertUpdated` | `factory-dispatchers:{factoryId}` | Updated `OperationalAlertDto` when existing alert occurrence count increments or operator acknowledges/assigns/resolves |

---

## 7. Phases 9–11 Endpoints Summary
- **Pilot & Validation**:
  - `POST /api/v1/feedback`, `GET /api/v1/feedback/mine` (User & Driver Portals)
  - `GET /api/v1/admin/validation/dataset-report`, `GET /api/v1/admin/pilot/feedback`, `PATCH /api/v1/admin/pilot/feedback/{feedbackId}`
- **Enterprise Auth & Integrations (`/api/v1/auth/enterprise/*` & `/api/v1/admin/integrations/*`)**:
  - `GET /api/v1/auth/enterprise/status`, `POST /api/v1/auth/enterprise/exchange`, `POST /api/v1/auth/enterprise/logout`
  - `GET /overview`, `POST /{domain}/sync`, `GET /runs`, `GET /dead-letters`, `POST /dead-letters/{id}/retry`, `GET /notifications`, `GET /identity-mappings`, `POST /identity/preview-mapping`
- **Operational Intelligence & Forecasting (`/api/v1/admin/analytics/*`)**:
  - `GET /api/v1/admin/analytics/intelligence?fromUtc=&toUtc=&mheTypeId=`
  - `GET /api/v1/admin/analytics/forecast?historyDays=30&horizonHours=24`
  - `POST /api/v1/admin/analytics/dispatch-advisories/apply`
