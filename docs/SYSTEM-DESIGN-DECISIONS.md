# System Design Decisions & Architecture Decision Records (ADRs)

This document captures every key architectural and engineering decision, the rationale behind it, alternatives evaluated, and operational trade-offs.

---

## ADR-001: Modular Monolith (.NET 10) vs. Microservices
- **Status**: Accepted
- **Decision**: Build a **Modular Monolith** inside `MHE.sln` (`MHE.Domain`, `MHE.Application`, `MHE.Infrastructure`, `MHE.API`) with 13 clearly bounded internal modules communicating through internal interfaces and domain events.
- **Alternatives Considered**:
  1. *Microservices (separate Booking, Dispatch, Routing, Tracking, Notification services)*: Rejected because initial single-factory deployment has no team-scaling or independent-release mandate; distributed transactions across Booking, Driver Acceptance, and MHE Asset Allocation would add sagas/2PC complexity, higher latency, and operational overhead without justification.
  2. *Unstructured N-Layer / Fat Controllers*: Rejected because tightly coupled code hinders testing and future extraction.
- **Trade-offs & Evolution Path**: Enforces strict module interfaces and project dependency rules (`Domain` zero external dependencies; `Application` depends only on `Domain`) so any high-throughput module (e.g., high-frequency GPS Tracking) can be extracted into a separate worker/service later with minimal refactoring.

---

## ADR-002: Clean Architecture & Dependency Inversion
- **Status**: Accepted
- **Decision**: Organize the backend into `Domain` (entities, state machine, pure A* math/graph value objects, domain rules), `Application` (use-case services, DTOs, validators, interfaces), `Infrastructure` (EF Core/PostgreSQL, Redis, SignalR dispatchers, background workers, OTel), and `API` (thin controllers, middleware, hubs).
- **Alternatives Considered**: Vertical slice scripts directly querying `DbContext` in controllers.
- **Consequences**: Pure domain logic (booking state transitions, A* pathfinding, Kalman filter, HMM/Viterbi, OTP rules) can be unit-tested at millisecond speed with zero database or network dependencies.

---

## ADR-003: Two Completely Separate Angular 19 Portals vs. Unified Role-Switched SPA
- **Status**: Accepted
- **Decision**: Create two independent Angular CLI 19 applications (`user-portal/` and `driver-portal/`) with independent routing, state management (Angular Signals + RxJS), responsive industrial UIs, and builds.
- **Alternatives Considered**: One Angular app with `/user` and `/driver` routes behind a role switch.
- **Rationale**: User Portal (floor requestors on desktop/kiosk screens optimizing quick MHE selection + live map monitoring) and Driver Portal (rugged tablets on moving MHE optimizing large touch targets, turn-by-turn factory navigation, and offline IndexedDB GPS buffering) have fundamentally different UX, bundle footprints, deployment targets, and provisioning security contexts. Separate apps prevent accidental code/route leakage and allow independent deploys.

---

## ADR-004: Provisioned Signed Factory-Context Tokens (No Login Screen) + Security Boundaries
- **Status**: Accepted
- **Decision**: Replace username/password login with server-issued cryptographically signed **Factory/Device Context Tokens** backed by `ProvisionedContexts` and validated on every HTTP/SignalR call via `FactoryContextAuthorizationMiddleware` -> `ICurrentFactoryContext`.
- **Alternatives Considered**:
  1. *Plain `X-Factory-Id` header*: **Rejected** — trivially spoofable from browser DevTools, violating requirement "Never trust a factory ID supplied freely by the frontend".
  2. *Full OIDC username/password login*: **Rejected** — explicitly prohibited ("There must be NO conventional login screen for either portal").
- **Security Limitations Explicitly Documented**: An unauthenticated kiosk browser cannot cryptographically bind a booking to a specific human employee. Mitigated via factory intranet isolation, revocation support in `ProvisionedContexts`, short token TTL/cookies, and full audit trails. Future Caterpillar SSO/OIDC plugs cleanly into `ICurrentFactoryContext`.

---

## ADR-005: PostgreSQL + PostGIS (with Indexed Coordinate Compatibility)
- **Status**: Accepted
- **Decision**: Use PostgreSQL as the primary ACID database, utilizing **PostGIS** `geography(Point, 4326)` + `GiST` indexes and `ST_DWithin` for meter-accurate radius discovery, while preserving indexed `Latitude`/`Longitude` numeric columns and a deterministic bounding-box + SQL Haversine fallback when running on PostgreSQL instances without the `postgis` extension enabled.
- **Alternatives Considered**:
  1. *Load all drivers into C# memory and compute Haversine*: **Rejected** — fails scalability requirement for large driver fleets across multi-factory operations.
  2. *NoSQL / MongoDB geospatial*: **Rejected** — weakens relational integrity and cross-entity ACID transactions needed for atomic Driver + MHE Asset allocation.

---

## ADR-006: Hybrid Redis + PostgreSQL Strategy (Not Pure In-Memory Dispatch)
- **Status**: Accepted
- **Decision**: Store hot ephemeral driver coordinates, Kalman states, rate-limit counters, and SignalR scale-out backplane in **Redis**, while persisting booking states, `BookingDriverNotifications` deduplication, assignments, MHE locks, and sampled/audit `DriverLocations` in **PostgreSQL**.
- **Alternatives Considered**:
  1. *Redis-only dispatch state*: Risk of losing active booking radius state or notified driver history on Redis eviction/restart.
  2. *PostgreSQL-only for every 1Hz GPS ping + SignalR scale-out*: Higher write contention at scale and inability to scale SignalR hubs across multiple backend replicas cleanly.
- **Resilience**: If Redis is briefly degraded, critical booking/acceptance/OTP workflows continue cleanly against PostgreSQL; GPS tracking writes degrade gracefully to PostgreSQL directly.

---

## ADR-007: Database-Backed `PeriodicTimer` Background Worker for 13-Second Radius Expansion
- **Status**: Accepted
- **Decision**: Implement `DynamicDispatchWorker` as an ASP.NET Core `BackgroundService` waking via `Channel<Guid>` (instant `T=0s` trigger) plus a 1-second `PeriodicTimer` evaluating PostgreSQL `NextRadiusExpansionAt <= UtcNow` using `FOR UPDATE SKIP LOCKED`.
- **Alternatives Considered**:
  1. *Angular frontend `setInterval` polling*: **Rejected** — explicitly prohibited, unreliable if browser closes/sleeps.
  2. *Per-booking in-memory `Task.Delay(13s)` timers*: **Rejected** — lost on API restart/deploy and breaks under horizontal scaling.
  3. *External message broker (Kafka/RabbitMQ) from day one*: **Deferred** — unnecessary operational complexity for a modular monolith; PostgreSQL-backed scheduling + `SKIP LOCKED` provides durable, multi-instance safe execution and leaves clean seams for Hangfire/RabbitMQ if multi-region scale ever requires it.

---

## ADR-008: Pessimistic Row Locks (`FOR UPDATE`) + Partial Unique Indexes for Atomic Acceptance
- **Status**: Accepted
- **Decision**: Handle driver acceptance inside an explicit PostgreSQL transaction locking `Bookings` (`FOR UPDATE`), then locking `DriverAvailability`, then locking one eligible `MheAssets` row (`FOR UPDATE SKIP LOCKED`), backed by partial unique database indexes (`uq_booking_active_assignment`, `uq_mhe_active_booking`, `uq_driver_active_booking`).
- **Alternatives Considered**:
  1. *Frontend button disable only*: Completely unsafe under race conditions.
  2. *Optimistic concurrency (`xmin`/version token) only*: Causes high retry storms when multiple drivers click Accept simultaneously and harder cross-row asset+driver locking.
- **Lock Ordering Discipline**: Always lock in canonical order `Bookings -> DriverAvailability -> MheAssets` to eliminate deadlocks.

---

## ADR-009: A* Algorithm on Factory Road Graph vs. Straight-Line / Dijkstra
- **Status**: Accepted
- **Decision**: Implement pure A* (`f(n) = g(n) + h(n)`) over directed `FactoryRoadNodes` and `FactoryRoadEdges` per factory, minimizing valid traversal distance `g(n)` (meters) with admissible/consistent geodesic Haversine heuristic `h(n)` (meters), then computing ETA along the selected path edges using edge speed limits & MHE max speed.
- **Alternatives Considered**:
  1. *Straight-line Haversine routing*: Prohibited; ignores walls, machinery bays, one-way aisles, and closed corridors.
  2. *Uninformed Dijkstra*: Valid shortest path, but explores full radial frontier; A* explores significantly fewer nodes on large plant graphs while guaranteeing exact optimality when `h(n) <= trueDistance`.
- **Edge Snapping**: Coordinates snap onto nearest valid accessible edge segment (virtual projection point) rather than forcing straight jumps to coarse nodes, and returns `NO_VALID_ROUTE` when disconnected/blocked.

---

## ADR-010: Decoupled Kalman Filter + HMM/Viterbi Map Matching Pipeline
- **Status**: Accepted
- **Decision**: Implement GPS denoising (2D Constant-Velocity Kalman Filter) and road-network snapping (HMM + Viterbi over nearby valid road edges) inside `MHE.Application.Tracking` / `MHE.Domain.Tracking`, strictly separated from `MHE.Domain.Routing` (A*).
- **Rationale**: Raw industrial GPS suffers multipath reflections off steel bays and cranes. Applying Kalman + Viterbi prevents false route-deviation alerts from 5–15m jitter while keeping A* clean, pure, and focused solely on optimal path computation.

---

## ADR-011: CSPRNG Hashed Single-Use Pickup OTP with Strict Channel Segregation
- **Status**: Accepted
- **Decision**: Generate 6-digit pickup OTPs using `System.Security.Cryptography.RandomNumberGenerator`, store `HMAC-SHA256(salt, otp)` (never plaintext), enforce 5-minute default expiry, max 5 attempts, per-booking verification rate limiting, and restrict plaintext transmission exclusively to User Portal endpoints/SignalR `OtpGeneratedForUser`.
- **Alternatives Considered**: Plaintext DB column or returning OTP in shared `BookingDto`. Rejected due to insider/driver-side bypass risk.

---

## ADR-012: Offline GPS Buffering & Idempotent Batch Sync in Driver Portal
- **Status**: Accepted
- **Decision**: Driver Portal stores unsent GPS telemetry in IndexedDB with `PointId` (UUID) and `ClientTimestampUtc` whenever connectivity drops, displaying explicit offline indicators. On reconnect, points flush sequentially via `/api/v1/tracking/locations/batch` with `Idempotency-Key`.
- **Safety Boundary**: Booking Acceptance, OTP Verification, and Delivery Completion never queue optimistically offline; they enforce explicit server confirmation.

---

## ADR-013: OpenTelemetry-Compatible Metrics + Structured Logging + API Idempotency
- **Status**: Accepted
- **Decision**: Expose OpenTelemetry-compatible `.NET` metrics (`System.Diagnostics.Metrics.Meter("MHE.Platform")`), W3C traceparent correlation headers (`CorrelationIdMiddleware`), emit Serilog compact JSON logs with correlation/factory/booking IDs, and enforce `Idempotency-Key` records (`IdempotencyRecords`) on critical mutating endpoints.

---

## ADR-014: Separate Angular 19 Admin & Operations Portal + 5-Role Admin RBAC
- **Status**: Accepted
- **Decision**: Deliver `admin-portal/` as a third independent Angular 19 application (port `4202`) gated by `AdminAccessGuard` enforcing five backend-verified roles (`SUPER_ADMIN`, `FACTORY_ADMIN`, `DISPATCH_OPERATOR`, `FLEET_MANAGER`, `READ_ONLY_AUDITOR`), logging denied escalations (`ADMIN_ROLE_DENIED`) to `audit_logs`.
- **Rationale**: Prevents mixing dispatcher analytics/provisioning controls into floor-kiosk `user-portal/` or handheld `driver-portal/` bundles while preserving strict per-factory isolation.

---

## ADR-015: Deduplicated Operational Alerting & Real-DB Fleet Utilization Formula
- **Status**: Accepted
- **Decision**: Persist operational exceptions (`RouteDeviation`, `TripDelay`, `GpsStale`, `LowMatchConfidence`, `NoDriverFound`, `OtpLockout`, `RoadBlocked`) in `operational_alerts` keyed by `(factory_id, deduplication_key)` while non-resolved, incrementing `occurrence_count` instead of flooding dispatchers with duplicate rows. Compute analytics MHE utilization transparently as `(Assigned Operating Seconds / Available Window Seconds) * 100`.
