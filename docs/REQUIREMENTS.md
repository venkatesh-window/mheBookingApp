# Requirements Specification — Caterpillar Industrial MHE Booking, Dynamic Dispatch & Live Tracking System

## 1. Purpose & Scope

This document defines the functional, non-functional, security, data-management, and verification requirements for the **Caterpillar Industrial Material Handling Equipment (MHE) Booking, Dynamic Dispatch & Live Tracking System**.

Unlike consumer ride-hailing apps, this platform is engineered for industrial factory logistics:
- Two **completely independent** responsive Angular 19 web applications (**User Portal** for floor personnel/requestors and **Driver Portal** for certified MHE operators).
- One centralized **ASP.NET Core (.NET 10) modular monolith backend** backed by **PostgreSQL** (with PostGIS spatial extensions where available) and **Redis**.
- **Zero conventional username/password login screens** — replaced with a **server-verified trusted factory-context and device-provisioning architecture**.
- Designed for **single-factory initial launch** with strict **multi-factory tenant isolation** baked into the schema, authorization layer, routing graphs, and dispatch engine from day one.








































---

## 2. Existing Codebase & Local Environment Audit

Before designing the system, the workspace (`c:\Users\gsven\mheBookingApp`) and host development environment were inspected:

| Check | Observed State | Architectural Impact |
| :--- | :--- | :--- |
| Workspace Directory | Empty (`c:\Users\gsven\mheBookingApp`) | Greenfield implementation matching the exact mandated folder structure. |
| .NET SDK | `.NET 10.0.404` (Runtime `10.0.15`) installed | Target `net10.0` natively across `MHE.Domain`, `MHE.Application`, `MHE.Infrastructure`, `MHE.API`, and test assemblies. |
| Node.js / npm | `v24.16.0` / `npm 11.13.0` | Compatible with Angular 19 CLI and standalone workspace tooling. |
| Database Service | `postgresql-x64-18` running locally (`psql.exe` present) | Primary relational/geospatial persistence ready for local integration testing and EF Core migrations. |
| Container Runtime | `docker` CLI not installed on current host | Provide complete `infrastructure/docker-compose.yml` & Dockerfiles for standard deployment; also support direct local execution against local PostgreSQL/Redis for host verification. |

---

## 3. Stakeholders & Actors

| Actor | Portal / Interface | Responsibilities |
| :--- | :--- | :--- |
| **Factory Requestor (Employee / Floor Supervisor)** | User Portal | Selects factory-authorized pickup/drop points, chooses MHE category, books immediate or scheduled trips, views driver assignment & live ETA/tracking, displays pickup OTP to driver, reports issues, optionally confirms final delivery. |
| **MHE Operator (Driver)** | Driver Portal | Sets availability, views assigned MHE details, receives real-time radius-filtered booking offers, accepts/rejects requests atomically, navigates via A* factory road routes, triggers `ARRIVED_AT_PICKUP`, enters OTP from requestor, delivers MHE, reports road blocks/safety issues, buffers GPS offline. |
| **Factory Dispatcher / Operations Admin** | Admin/Import APIs & Dispatcher Feed | Imports factory boundaries, locations, road graphs, MHE inventory, and driver qualifications (CSV/JSON); configures dispatch radii, intervals, delay/deviation thresholds; monitors delay & wrong-route alerts. |
| **Dispatch & Tracking Engine (System)** | Backend Background Workers & SignalR | Executes 13-second expanding-radius discovery, releases scheduled bookings, enforces atomic acceptance, runs A* routing, filters GPS via Kalman + HMM/Viterbi, detects delays/deviations, generates hashed OTPs, writes immutable audit logs. |

---

## 4. Functional Requirements

### 4.1 Authentication, Provisioning & Multi-Factory Isolation (`FR-AUTH`)
- **FR-AUTH-01**: Neither portal shall render a username/password login form.
- **FR-AUTH-02**: Every factory shall have a unique UUID `FactoryId` and unique factory code (e.g., supplied via factory import dataset).
- **FR-AUTH-03**: Every User Portal deployment/kiosk and Driver Portal device shall operate under a server-issued, cryptographically signed **Trusted Factory Context Token** (`ProvisionedContexts` registry).
- **FR-AUTH-04**: Every protected REST endpoint and SignalR hub connection shall validate the signed context on the server (`ICurrentFactoryContext`). Client-supplied `factoryId` parameters in headers, query strings, or request bodies shall never override the verified token context; mismatches must fail with `403 Forbidden` and an audit entry.
- **FR-AUTH-05**: All queries and commands across MHE inventory, locations, road graphs, drivers, bookings, tracking sessions, and notifications must filter strictly by the authorized `FactoryId`. Cross-factory leakage is strictly prohibited.
- **FR-AUTH-06**: Context resolution must be encapsulated behind `ICurrentFactoryContext` so a future enterprise Identity Provider (OIDC / Entra ID / PingFederate) can replace anonymous/kiosk provisioning without altering business modules.

#### Documented Security Limitations of Browser Sessions Without Login
1. **No Individual User Identity**: Without user-level SSO, an anonymous or kiosk browser session proves *which provisioned factory portal/station* initiated a booking, not *which specific human employee* sat at the terminal (unless an optional employee badge/station identifier is recorded as unverified metadata or verified via future SSO).
2. **Shared Workstation / Physical Access Risk**: If a provisioned browser token is stored in browser storage (`localStorage` / `sessionStorage`) on an unlocked floor terminal, anyone with physical console access or XSS capability could replay bookings within that factory context.
3. **Mitigations Required for Production**: Deploy User Portals on factory-segmented VLANs/intranets, issue short-lived HttpOnly `SameSite=Strict` session cookies via an internal provisioning gateway or mTLS client certificates for driver tablets, enable strict Content Security Policy (CSP), and support rapid context key rotation/revocation via `ProvisionedContexts`.

### 4.2 User Portal & Booking Management (`FR-USER`)
- **FR-USER-01**: Home screen provides: Pickup Location selection (interactive factory map, searchable list, factory markers, or validated factory coordinates), Drop Location selection, MHE Category cards (loaded dynamically from PostgreSQL `MheTypes` + factory availability summary), Booking Type (`IMMEDIATE` or `SCHEDULED`), and `Book MHE` trigger.
- **FR-USER-02**: Pickup and drop locations must lie within the authorized factory's geofence and belong to that factory.
- **FR-USER-03**: MHE category cards show image/icon, category name, capacity range/specifications, and live availability count, **without revealing a specific MHE asset number** until driver acceptance & allocation completes.
- **FR-USER-04**: **Immediate Bookings** transition immediately from `CREATED` to `SEARCHING_FOR_DRIVER` and start radius dispatch at `T = 0s`.
- **FR-USER-05**: **Scheduled Bookings** capture target date/time and required duration window, validate slot rules, verify projected factory MHE & qualified driver capacity without double-booking, persist in `CREATED` (`IsScheduled = true`), and automatically enter `SEARCHING_FOR_DRIVER` at the configured release lead time.
- **FR-USER-06**: Searching screen displays live Booking ID, MHE category, pickup, destination, current search radius (m), count of eligible drivers notified, and countdown/progress to next expansion.
- **FR-USER-07**: Upon driver acceptance, User Portal receives SignalR `BookingAccepted` and renders an assignment confirmation modal showing allocated MHE Asset Number (from DB), driver identifier/name, MHE category, booking ID, ETA, and driver location, plus navigation to the Live Tracking map.

### 4.3 Dynamic Radius-Based Driver Discovery & Atomic Acceptance (`FR-DISP`)
- **FR-DISP-01**: Dispatch runs server-side via reliable backend background workers (`DynamicDispatchWorker`), never driven by frontend timers.
- **FR-DISP-02**: Radius progression defaults to **100m initial**, **+100m increment**, **every 13 seconds**, up to a configurable factory **Maximum Radius**. All parameters are configurable per factory (`FactoryDispatchConfigs`) and default configuration.
- **FR-DISP-03**: Driver eligibility requires ALL 7 checks:
  1. Belongs to the booking's `FactoryId` (`DriverFactoryAssignments`).
  2. Currently `AVAILABLE` / `ONLINE` (`DriverAvailability`) with fresh heartbeat.
  3. Not occupied by another active booking.
  4. Holds valid non-expired `DriverQualification` for the requested `MheTypeId`.
  5. Holds an active authorized factory context (`ProvisionedContexts`).
  6. Geospatial distance from driver's latest valid position to pickup location is `<= CurrentSearchRadiusMeters` (computed in PostgreSQL/PostGIS, not full-table in-memory scans).
  7. No overlapping confirmed/scheduled booking conflict for the driver or candidate compatible MHE asset.
- **FR-DISP-04**: Previously notified drivers (`BookingDriverNotifications` for the current booking & dispatch attempt) must never receive duplicate notifications on subsequent 13-second radius expansions.
- **FR-DISP-05**: Newly entering eligible drivers (when radius expands or a driver becomes available inside the active radius) receive real-time `NewBookingRequest` via SignalR with pickup, drop, MHE category, required capacity, approximate distance, request timestamp, and Accept/Reject controls.
- **FR-DISP-06**: Driver acceptance is **atomic and race-safe** under PostgreSQL transactions + row-level locks (`FOR UPDATE`) + unique partial indexes:
  - Exactly one driver wins per booking.
  - Exactly one compatible `MheAsset` is locked and allocated (`ALLOCATED`).
  - Concurrent accept attempts by other drivers fail gracefully (`409 Conflict`) and receive real-time offer-closed notifications.
  - One MHE asset cannot be allocated to overlapping active or scheduled bookings.
- **FR-DISP-07**: If maximum radius completes without acceptance, booking transitions to `DRIVER_NOT_FOUND`, notifies the user with Retry/Cancel options, and retains complete dispatch history.

### 4.4 Driver Portal (`FR-DRV`)
- **FR-DRV-01**: Driver home screen displays online/offline connectivity state, availability toggle (`AVAILABLE` / `OFFLINE` / `ON_BREAK`), currently assigned/checked-out MHE asset details (if any), incoming live requests, active trip, and past assignments.
- **FR-DRV-02**: Accepting a request transitions the driver directly to the active navigation screen showing allocated MHE asset number, pickup & drop locations, A* shortest valid route to pickup, route distance, ETA, and workflow controls.
- **FR-DRV-03**: Rejecting a request records the driver's response (`BookingDriverNotifications.Response = REJECTED`) so it is not re-sent for that attempt.
- **FR-DRV-04**: After pickup verification (`PICKUP_VERIFIED`), the driver portal recalculates and displays the A* shortest valid route from pickup to destination.

### 4.5 A* Routing Engine (`FR-RTE`)
- **FR-RTE-01**: All route calculations use the factory's directed weighted road-network graph (`FactoryRoadNodes` + `FactoryRoadEdges`), never straight-line geometry.
- **FR-RTE-02**: A* implements `f(n) = g(n) + h(n)` with an admissible, consistent distance-based geodesic heuristic `h(n)` (Haversine meters).
- **FR-RTE-03**: Routing enforces one-way restrictions, road closures (`CLOSED`/`BLOCKED`), restricted zones, road accessibility/MHE compatibility (`AllowedMheTypes`, clearance/weight limits), and graph connectivity.
- **FR-RTE-04**: If no valid route exists between snapped start and target nodes, the engine returns an explicit `NO_VALID_ROUTE` domain error rather than synthesizing an invalid straight-line path.
- **FR-RTE-05**: Each factory owns an isolated road graph supporting future multi-factory rollout.

### 4.6 Live Tracking & ETA (`FR-TRK`)
- **FR-TRK-01**: Driver GPS telemetry is validated on the backend for factory context + active booking assignment before persistence or SignalR broadcast.
- **FR-TRK-02**: User Portal live tracking map updates incrementally via SignalR (`DriverLocationUpdated`) without page reloads, rendering driver marker, pickup/drop markers, A* route polyline, remaining road distance, road-based ETA, connectivity badge, and last update age.
- **FR-TRK-03**: ETA is calculated from remaining A* road-network distance along remaining edges, edge speed limits / MHE speed capabilities, and location freshness.

### 4.7 Pickup OTP Verification & Delivery Completion (`FR-OTP`, `FR-DLV`)
- **FR-OTP-01**: When driver marks `ARRIVED_AT_PICKUP`, backend generates a cryptographically random 6-digit OTP (`RandomNumberGenerator`), hashes it (`HMAC-SHA256` with per-record salt + server secret), stores it in `DeliveryOtps` with configurable short TTL (default 5 minutes) and max attempts (default 5), and transitions booking to `OTP_PENDING`.
- **FR-OTP-02**: OTP plaintext is pushed ONLY to the User Portal (`OtpGeneratedForUser` / User booking status endpoint) and **NEVER** returned in any Driver-facing API response or SignalR event.
- **FR-OTP-03**: OTP verification enforces single-use consumption, expiration check, max-attempt lockout, rate limiting, and audit logging.
- **FR-DLV-01**: Driver cannot mark `COMPLETED` unless pickup has been verified (`PICKUP_VERIFIED` -> `EN_ROUTE_TO_DESTINATION` / `ARRIVED_AT_DESTINATION`).
- **FR-DLV-02**: Factory config flag `RequireEmployeeDeliveryConfirmation` controls whether driver's `Delivered` action directly completes the booking (`COMPLETED`) or moves to `ARRIVED_AT_DESTINATION` awaiting User Portal confirmation.
- **FR-DLV-03**: Completion releases MHE asset & driver availability (per operational workflow), logs `DeliveryVerifications`, and emits `DeliveryCompleted` to User Portal triggering the **"MHE DELIVERED SUCCESSFULLY"** summary modal.

### 4.8 Advanced Tracking: Kalman, HMM/Viterbi, Delay & Route Deviation (`FR-ADV`)
- **FR-ADV-01**: Raw GPS points pass through a 2D Constant-Velocity **Kalman Filter** (separate from A*) to suppress indoor/industrial multipath jitter.
- **FR-ADV-02**: Filtered coordinates are matched onto valid factory road edges using a **Hidden Markov Model (HMM) + Viterbi** decoder.
- **FR-ADV-03**: **Wrong-Route Detection** evaluates Viterbi-matched path deviation against the assigned A* route using configurable distance thresholds (`DeviationThresholdMeters`) and temporal/consecutive-sample hysteresis to avoid false alarms from GPS noise.
- **FR-ADV-04**: **Delay Detection** detects ETA slippage (`CurrentTime + RemainingEta > BaselineEta + DelayThresholdSeconds`) and unexpected stops (`Speed < StopThresholdMps` for `> StopDurationThresholdSeconds`).
- **FR-ADV-05**: Both User Portal and Driver Portal support structured issue reporting (`DelayReports`) persisted with timestamps and forwarded to dispatchers.

### 4.9 Offline Resilience (`FR-OFF`)
- **FR-OFF-01**: Driver Portal detects network/SignalR disconnection, displays explicit connectivity state, and buffers GPS coordinates with client capture timestamps and idempotency keys in IndexedDB/localStorage.
- **FR-OFF-02**: On reconnection, buffered GPS updates synchronize chronologically via an idempotent batch API (`/api/v1/tracking/locations/batch`), updating UI/maps while flagging stale positions (`Age > StaleLocationThresholdSeconds`).
- **FR-OFF-03**: Critical transactional operations (booking creation, atomic driver acceptance, OTP verification, delivery completion) **always require server confirmation** and never appear succeeded while offline.

### 4.10 Factory, MHE & Road-Network Data Import (`FR-IMP`)
- **FR-IMP-01**: System provides validated CSV and JSON import endpoints & pipelines for Factories, FactoryLocations, MheTypes, MheAssets, Drivers/Qualifications, and FactoryRoadNodes/FactoryRoadEdges.
- **FR-IMP-02**: Import validates duplicate MHE asset numbers, missing/unknown factory references, missing equipment types, non-positive capacities, out-of-bounds/invalid coordinates, disconnected/invalid road edge node references, and inconsistent operational/availability states.
- **FR-IMP-03**: No fabricated Caterpillar asset inventory or real factory coordinates shall be hardcoded as production data.

---

## 5. Non-Functional Requirements

| Category | Target / Standard |
| :--- | :--- |
| **Dispatch Timing Accuracy** | 13-second expansion intervals evaluated with `<= 1s` drift under normal load via persistent `NextRadiusExpansionAt` timestamps and 1s worker tick. |
| **Concurrency & Atomicity** | Zero double-allocations under concurrent driver acceptance races (enforced by PostgreSQL row locks + unique partial constraints). |
| **Geospatial Query Scalability** | Driver discovery executes inside PostgreSQL using spatial/coordinate indexes (`GiST` / composite factory+status+lat/lon), never scanning all drivers in C# memory. |
| **API Idempotency** | Mutating endpoints (`Book`, `Accept`, `VerifyOtp`, `CompleteDelivery`, `BatchGpsSync`) support `Idempotency-Key` tracked in `IdempotencyRecords`. |
| **Observability** | Structured JSON logging (correlation ID, `FactoryId`, `BookingId`, `DriverId`), OpenTelemetry traces & metrics (`OTLP` export compatible). |
| **Resilience** | Graceful degradation if Redis is temporarily unavailable (fallback/audit durability in PostgreSQL); automatic SignalR reconnect with jittered backoff. |
| **Usability & Responsiveness** | Responsive layouts across desktop monitors (User Portal dispatch desks) and industrial rugged tablets (Driver Portal, >=44px touch targets, high contrast). |

---

## 6. Pending Factory Datasets & Data Gaps (To Be Provided / Imported)

Per project governance, **real Caterpillar factory data is NOT invented**. Before live production rollout for a specific plant, the following datasets must be imported via the Phase 2/Phase 8 import pipelines:

1. **Factory Master & Geofence Dataset**: Official factory codes, names, timezones, geofence polygons/bounding radii, and per-factory dispatch/OTP/delay/confirmation rules.
2. **Factory Locations Dataset**: Official bays, docks, staging zones, assembly lines, and GPS/local-grid coordinates.
3. **Factory Road-Network Graph**: Verified `FactoryRoadNodes` (junctions, turns, dock entries) and `FactoryRoadEdges` (distances, speed limits, one-way flags, MHE clearance/weight restrictions, restricted zones).
4. **MHE Types & Asset Inventory**: Actual Caterpillar MHE categories, capacities, asset registration numbers, initial operational status, and home zones.
5. **Driver Roster & Qualification Matrix**: Provisioned driver identifiers, factory assignments, and valid MHE category certifications.

*(During development and automated testing, synthetic/anonymized test fixtures clearly labeled `SAMPLE-TEST` will be used exclusively for verification and kept strictly separate from production import scripts.)*
