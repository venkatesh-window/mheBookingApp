# High-Level Design (HLD) — Caterpillar Industrial MHE System

## 1. Architectural Overview

The **Caterpillar Industrial MHE Booking, Dynamic Dispatch & Live Tracking System** uses a **Client–Server Modular Monolith** architecture structured with **Clean Architecture** boundaries:

1. **Three Completely Independent Angular 19 Web Applications**:
   - **User Portal (`user-portal/`, port `4200`)**: Industrial floor-requestor UI for booking MHE, watching 13-second radius search progress, receiving driver/asset assignment popups, viewing live tracking maps + Kalman/HMM confidence + ETA, displaying pickup OTP, and confirming/reporting issues.
   - **Driver Portal (`driver-portal/`, port `4201`)**: Rugged tablet/console operator UI for toggling availability, viewing assigned MHE details, receiving real-time offers, accepting/rejecting requests, navigating A* factory routes, verifying pickup OTP, completing deliveries, reporting blockers, and buffering GPS offline.
   - **Admin & Operations Console (`admin-portal/`, port `4202`)**: Role-scoped (`SUPER_ADMIN`, `FACTORY_ADMIN`, `DISPATCH_OPERATOR`, `FLEET_MANAGER`, `READ_ONLY_AUDITOR`) factory control tower for live fleet tracking, `OperationalAlert` triage & resolution, MHE/driver/road-network CRUD + connectivity validation, dispatch/OTP policy configuration, analytics + CSV export, provisioning, and audit inspection.
2. **One Centralized ASP.NET Core (.NET 10) Backend (`backend/`)**:
   - Organizes all 13 business & platform modules inside a unified deployment unit (`MHE.Domain`, `MHE.Application`, `MHE.Infrastructure`, `MHE.API`).
3. **Polyglot Persistence & Real-Time Layer**:
   - **PostgreSQL (PostGIS-enabled)** as the transactional source of truth (ACID locks, normalized schema, factory isolation, geospatial queries, immutable audit trail).
   - **Redis** for sub-second driver telemetry caching, SignalR scale-out backplane, active dispatch state acceleration, and distributed rate-limit counters.
   - **ASP.NET Core SignalR** for low-latency bi-directional notifications & live GPS streaming.

---

## 2. System Context & Container Architecture

```mermaid
flowchart TB
    subgraph PlantFloor["Factory Floor / Intranet Boundary"]
        UP["User Portal\n(Angular 19 Standalone SPA + Signals + Leaflet)"]
        DP["Driver Portal\n(Angular 19 Standalone SPA + IndexedDB Offline Queue + Leaflet)"]
    end

    subgraph Edge["Ingress & Reverse Proxy"]
        GW["Nginx / Reverse Proxy\n(TLS Termination, WebSocket Upgrade, Security Headers)"]
    end

    subgraph Backend["Centralized .NET 10 Modular Monolith (MHE.API)"]
        AUTH["Factory Context Auth\n(Signed Token Middleware)"]
        REST["REST Controllers\n(/api/v1/*)"]
        HUBS["SignalR Hubs\n(BookingHub, DriverHub, TrackingHub)"]
        APP["Application Modules\n(Booking, Dispatch, Assignment, Routing, Tracking, OTP, Delay/Deviation, Import, Audit)"]
        BG["Background Workers\n(DynamicDispatchWorker 13s, ScheduledBookingWorker, StaleSessionMonitor)"]
    end

    subgraph Data["Data & Observability"]
        PG[("PostgreSQL + PostGIS\n(ACID Source of Truth)")]
        RD[("Redis\n(Hot GPS, SignalR Backplane, Rate Limits)")]
        OTEL["OpenTelemetry Collector\n(Traces, Metrics, Structured Logs)"]
    end

    UP -->|HTTPS REST + WSS SignalR| GW
    DP -->|HTTPS REST + WSS SignalR| GW
    GW --> AUTH
    AUTH --> REST
    AUTH --> HUBS
    REST --> APP
    HUBS --> APP
    BG --> APP
    APP --> PG
    APP --> RD
    HUBS --> RD
    Backend -->|OTLP| OTEL
```

---

## 3. Modular Monolith Structure (13 Modules)

Inside `backend/`, dependencies point strictly inward (`API` & `Infrastructure` -> `Application` -> `Domain`):

| # | Module | Primary Responsibilities | Layer Span |
| :-: | :--- | :--- | :--- |
| 1 | **Factory Management** | Factory registry, geofences, `FactoryLocations`, per-factory `FactoryDispatchConfigs`, data import validation. | Domain / App / Infra / API |
| 2 | **MHE Management** | `MheTypes`, `MheAssets`, equipment capabilities, operational status, availability tracking. | Domain / App / Infra / API |
| 3 | **Driver Management** | `Drivers`, `DriverFactoryAssignments`, `DriverAvailability`, `DriverQualifications`. | Domain / App / Infra / API |
| 4 | **Booking Management** | Booking lifecycle, immediate/scheduled creation, capacity verification, state machine transitions, cancellation. | Domain / App / Infra / API |
| 5 | **Dynamic Dispatch** | 13-second expanding radius background worker, geospatial SQL eligibility query, `BookingDriverNotifications` deduplication, `DRIVER_NOT_FOUND` expiration. | App / Infra (Worker) |
| 6 | **Driver Assignment** | Atomic PostgreSQL transaction acceptance (`FOR UPDATE`), compatible MHE asset locking, rejection tracking, loser notification. | App / Infra |
| 7 | **Route Management** | `FactoryRoadNodes`, `FactoryRoadEdges`, graph caching, map-to-graph coordinate snapping, `Routes` persistence. | Domain / App / Infra / API |
| 8 | **A* Routing Engine** | Pure graph A* (`f(n)=g(n)+h(n)`), consistent geodesic heuristic, one-way/closure/restriction/MHE clearance enforcement, road-based ETA. | Domain / App |
| 9 | **GPS Tracking** | Live GPS ingestion, Redis hot coordinates, `DriverLocations`, `TrackingSessions`, offline batch sync, timestamp ordering, stale detection. | Domain / App / Infra / API / Hub |
| 10 | **OTP Verification** | CSPRNG 6-digit OTP generation, HMAC-SHA256 hashing, short TTL, single-use enforcement, rate-limited verification, non-leakage. | App / Infra / API |
| 11 | **Notification Management** | Persistent `Notifications`, SignalR hubs (`BookingHub`, `DriverHub`, `TrackingHub`), server-enforced group membership. | App / Infra / API |
| 12 | **Delay & Deviation Detection** | 2D Kalman GPS smoothing, HMM + Viterbi map matching, configurable hysteresis route-deviation detection, ETA delay alerts, issue reporting. | App / Infra / API |
| 13 | **Audit Logging** | Immutable `AuditLogs`, `IdempotencyRecords`, security violation logs, actor/transition trails. | Domain / App / Infra |
| 14 | **Admin Operations & Alerting** | 5-role RBAC (`AdminAccessGuard`), `OperationalAlert` lifecycle & deduplication, master CRUD, road connectivity validator, utilization analytics & CSV export, system health/latency probes. | Domain / App / Infra / API |

---

## 4. Trusted Factory-Context & Multi-Factory Security Model

### 4.1 No Login Screen, Strict Factory Authorization
Because neither portal renders a username/password screen, identity and tenant boundaries rely on **Provisioned Context Credentials**:
1. **Factory Provisioning**: Each factory has a unique UUID `FactoryId`.
2. **Portal/Device Provisioning**:
   - A User Portal deployment/kiosk is provisioned with a server-signed **Factory Context Token** (`ContextType = USER_PORTAL`, `FactoryId`, `StationCode`).
   - A Driver Portal tablet/session is provisioned with a server-signed **Driver Device Token** (`ContextType = DRIVER_PORTAL`, `FactoryId`, `DriverId`, `DeviceId`).
3. **Server-Side Verification**:
   - Every HTTP request passes through `FactoryContextAuthorizationMiddleware`.
   - Every SignalR connection authenticates during WebSocket negotiation (`OnConnectedAsync`) using the signed token (`Authorization` header or SignalR `access_token` query token over TLS).
   - Tokens are signed with HMAC-SHA256 (or asymmetric EdDSA/RSA in multi-cluster setups) using a backend secret key, checked against `ProvisionedContexts` revocation/expiration state (cached in Redis).
4. **Zero Client Trust**:
   - Any `factoryId` sent by the client in headers/URL/body is validated against `ICurrentFactoryContext.FactoryId` and **rejected (`403`)** on mismatch.
   - All EF Core queries apply `FactoryId` isolation predicates (and Global Query Filters on factory-owned entities) so cross-factory data access is structurally impossible in application queries.

### 4.2 Documented Security Limitations & Enterprise SSO Path
- **Limitation**: Without individual employee sign-in, the User Portal authenticates the *authorized factory workstation/kiosk*, not the individual human operator. Anyone with physical access to an unlocked factory kiosk or XSS access to its storage could place bookings under that factory context.
- **Compensating Controls**: Factory-network isolation (intranet/VPN/VLAN), short-lived `HttpOnly; Secure; SameSite=Strict` provisioning cookies or device mTLS certificates, strict CSP headers, rate limiting, and audit logging of IP/User-Agent/StationId.
- **Zero-Redesign IdP Upgrade**: Business modules depend solely on `ICurrentFactoryContext` (`FactoryId`, `ActorId`, `ActorRole`, `DriverId`). Adding Caterpillar OIDC/Entra ID authentication later only adds an OIDC claims mapper to `ICurrentFactoryContext`.

---

## 5. Core Real-Time & Geospatial Data Flows

### 5.1 Dynamic Radius Dispatch Flow (13-Second Interval)
1. Requestor submits immediate booking -> persisted in PostgreSQL (`Bookings.Status = SEARCHING_FOR_DRIVER`, `CurrentSearchRadiusMeters = 100`, `NextRadiusExpansionAt = T0 + 13s`).
2. `DynamicDispatchWorker` immediately executes `T = 0s` eligibility query in PostgreSQL (`FactoryId` match + `DriverAvailability = AVAILABLE` + `DriverQualification` match + no active/conflicting booking + compatible operational MHE exists + `ST_DWithin` / indexed Haversine `<= 100m` + `NOT EXISTS` in `BookingDriverNotifications`).
3. Newly matched drivers receive `NewBookingRequest` via `DriverHub` (`driver:{driverId}` SignalR group) and rows are inserted into `BookingDriverNotifications`.
4. Every 13 seconds (`NextRadiusExpansionAt <= UtcNow`), radius increments (`+100m`) up to `FactoryDispatchConfigs.MaxRadiusMeters`. Only *newly covered* drivers receive the offer.
5. First driver to `POST /api/v1/driver/bookings/{id}/accept` acquires PostgreSQL `FOR UPDATE` row lock, allocates a compatible `MheAsset`, sets `ACCEPTED`, computes A* route to pickup, notifies User Portal (`BookingAccepted` with actual `MheAsset.AssetNumber`), and sends `BookingOfferClosed` to losing notified drivers.

### 5.2 Tracking, Kalman, HMM/Viterbi & ETA Pipeline
1. Driver Portal sends GPS fix (`lat, lon, accuracy, speed, heading, clientTimestampUtc, pointId`).
2. Backend validates driver owns active booking in authorized factory.
3. **Kalman Filter** (`IKalmanGpsFilter`) denoises coordinates using driver's prior filtered state from Redis.
4. **HMM + Viterbi Map Matcher** (`IHmmMapMatcher`) snaps recent filtered trajectory onto valid `FactoryRoadEdges`, eliminating GPS multipath jitter.
5. **ETA & Deviation Engine** projects snapped position onto active A* `Routes` sequence:
   - Computes remaining road-network distance & edge-speed-weighted ETA.
   - Evaluates route deviation & delay against configurable hysteresis thresholds (`RouteDeviationEvents`, `DelayReports`).
6. Updates Redis hot state + `DriverLocations` in PostgreSQL and emits `DriverLocationUpdated` to `booking:{bookingId}` SignalR group.

---

## 6. Deployment, Scalability & Observability

### 6.1 Horizontal Scaling Readiness
- **Stateless API Tier**: Multiple `MHE.API` instances can sit behind Nginx/load balancer because:
  - SignalR state uses the **Redis Backplane**.
  - Hot GPS/Kalman state lives in **Redis** (with PostgreSQL fallback).
  - Dispatch radius scheduling uses PostgreSQL row locks (`FOR UPDATE SKIP LOCKED` in `DynamicDispatchWorker`) so multiple workers never double-process the same booking expansion tick.

### 6.2 Observability Stack
- **Structured Logging**: Serilog JSON (`CompactJsonFormatter`) enriched with `TraceId`, `SpanId`, `CorrelationId`, `Application`, `FactoryId`, `BookingId`, and `ErrorCode`.
- **OpenTelemetry-Compatible Metrics & Tracing**: `System.Diagnostics.Metrics.Meter("MHE.Platform", "1.0.0")` (`mhe.bookings.created`, `mhe.bookings.completed`, `mhe.security.otp_lockouts`, `mhe.tracking.route_deviations`, `mhe.tracking.gps_points_processed`, `mhe.tracking.pipeline_latency_ms`, `mhe.operations.alerts_raised`) plus W3C traceparent propagation via `CorrelationIdMiddleware`.
- **Health Checks**: `/health/live` (process liveness), `/health/ready` (PostgreSQL probe via `AddNpgSql` + `DispatchAndIntegrationHealthCheck`), `/health`, and `/api/v1/admin/system/health-metrics`.

---

## 7. Phases 9–12 Additions (Pilot Readiness, Enterprise Integrations & Analytics)
- **Pilot Readiness & Feedback (`Phase 9`)**: Factory dataset validation reports (`GET /api/v1/admin/validation/dataset-report`), `is_pilot` plant classification, and bidirectional `PilotFeedback` capture from User/Driver/Admin portals.
- **Enterprise Auth & System Adapters (`Phase 10`)**: Optional OIDC/OAuth2 JWT validation (`OidcExternalIdentityService`), strict server-side claim mapping, per-domain adapters (`EmployeeDirectory`, `DriverRoster`, `MheInventory`, `Maintenance`, multi-channel `Notifications`) with `InMemoryCircuitBreakerRegistry`, dead-letter replay queue, and Production startup guards blocking test/sandbox adapters.
- **Optimization & Gated Forecasting (`Phase 11`)**: `OperationalIntelligenceService` for interval-merged fleet time-state utilization, Driver Workload CV, GPS quality exclusions, explainable recommendations, admin-approved dispatch advisories, and chronologically backtested `DemandForecastReport` gated on `>= 7` active days & `>= 14` hourly buckets.
