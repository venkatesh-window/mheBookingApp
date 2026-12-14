# Caterpillar Industrial MHE Booking, Dispatch & Tracking System — Complete Replication Blueprint

This document is an **as-built, implementation-grade engineering blueprint** of the **Caterpillar Industrial MHE Booking, Dynamic Dispatch & Live Tracking System** (`mheBookingApp`). It is written directly from the verified source code so an engineer or AI team can understand, recreate, customize, deploy, and verify every layer of the platform from scratch.

> **Important Note on Documentation Currency:** Early architecture documents in `docs/` (`REQUIREMENTS.md`, `HLD.md`, `LLD.md`, `PHASE-1`–`PHASE-12`) record the original 12-phase design history (including an `admin-portal` and mandatory token login walls). Later operational commits intentionally evolved the live product into a **2-portal Open-Access architecture** (`user-portal` + `driver-portal`) seeded with real plant divisions, 114 fleet assets, 46 shared plant coordinates, bidirectional unrestricted road geometry (`R01`–`R09`), Uber/Rapido live search & tracking UX, 20 m geofences, and automated A* route travel simulation for testing. **This blueprint documents the exact current as-built codebase.**

---

## 1. System Overview & As-Built Topology

The platform is an industrial Material Handling Equipment (MHE) request, dispatch, routing, OTP verification, and live GPS tracking system across factory divisions. Unlike ride-hailing apps:

- Employees book by **MHE category** (`Forklift`, `BOPT`, `High Reach`, `Tow Truck`, `Others`), **pickup/drop plant bays**, and **booking mode** (`Book Now` or `Schedule Later`).
- Specific **MHE asset numbers** (`AssetNumber`) are allocated **atomically** in PostgreSQL only when a qualified operator within the expanding search radius accepts.
- Routes are computed exclusively on the factory road network (`R01`–`R09`) using a **from-scratch A\* shortest-path engine** (`f(n) = g(n) + h(n)`), never straight-line distance.
- Live operator telemetry passes through a **4-state 2D Kalman filter** + **HMM/Viterbi map matcher** before driving ETA and route-deviation detection.
- Pickup handoff requires server-side **20 m geofence validation** and an **HMAC-SHA256 6-digit OTP** displayed exclusively to the User Portal.

```mermaid
flowchart LR
  subgraph Portals["Two Independent Angular 19 SPAs (Open-Access by Default)"]
    UP["User Portal\nuser-portal (:4200 / Vercel)\nBook / Radar / Live Track / OTP"]
    DP["Driver Portal\ndriver-portal (:4201 / Vercel)\nSingle-MHE Check-In / Offers / Trip + IndexedDB"]
  end

  subgraph Backend["Centralized .NET 10 Modular Monolith (backend / Render)"]
    API["MHE.API\nREST Controllers (/api/v1/*)\nSignalR Hubs (/hubs/booking, /hubs/driver, /hubs/tracking)\nMiddleware + Rate Limiter + Swagger"]
    APP["MHE.Application\nDispatch, Atomic Accept, A* Service,\nTracking Pipeline, ETA, Deviation, OTP"]
    DOM["MHE.Domain\nEntities, BookingStateMachine, GeoMath,\nAStarRoutingEngine, KalmanGpsFilter2D, HmmMapMatcher"]
    INF["MHE.Infrastructure\nMheDbContext (EF Core), MheCatalogSeeder,\nDynamicDispatchWorker (1s tick), Repositories"]
  end

  subgraph Data["Persistence & Messaging"]
    PG[("PostgreSQL 17+\n(+ Optional PostGIS)\n34 Tables · Factory Tenant Isolation")]
    RD[("Redis (Optional)\nSignalR Backplane")]
  end

  UP <-->|"HTTPS JSON + SignalR (/hubs/booking)"| API
  DP <-->|"HTTPS JSON + SignalR (/hubs/driver)"| API
  API --> APP --> DOM
  APP --> INF --> PG
  API -. "optional Redis backplane" .-> RD
```

### 1.1 Exact Repository Layout

```text
mheBookingApp/
├── user-portal/                       # Independent Angular 19 SPA (User/Employee Portal)
│   ├── scripts/write-runtime-config.mjs
│   ├── angular.json                   # Serves on port 4200, builds dist/user-portal/browser
│   ├── package.json
│   ├── vercel.json
│   └── src/
│       ├── index.html                 # Loads <script src="runtime-config.js"></script>
│       ├── environments/              # environment.ts (prod) & environment.development.ts
│       └── app/
│           ├── app.routes.ts          # '', bookings/:id/dispatch, bookings/:id/track, history
│           ├── core/                  # API service, FactoryContextStore, interceptor, UserSignalRService
│           ├── features/              # home-booking, dispatch-search, live-tracking, history
│           └── shared/components/     # factory-map, location-combobox, industrial-icon
├── driver-portal/                     # Independent Angular 19 SPA (Operator Terminal)
│   ├── scripts/write-runtime-config.mjs
│   ├── angular.json                   # Serves on port 4201, builds dist/driver-portal/browser
│   ├── package.json
│   ├── vercel.json
│   └── src/
│       ├── index.html                 # Loads <script src="runtime-config.js"></script>
│       ├── environments/
│       └── app/
│           ├── app.routes.ts          # '', trip/:bookingId
│           ├── core/                  # API service, DriverContextStore, OfflineGpsQueueService (IndexedDB), DriverSignalRService
│           ├── features/              # driver-home, active-trip (with A* route simulator)
│           └── shared/components/     # driver-map, driver-icon
├── backend/
│   ├── MHE.sln
│   ├── src/
│   │   ├── MHE.Domain/                # Entities, Enums, StateMachine, GeoMath, A*, Kalman, HMM/Viterbi
│   │   ├── MHE.Application/           # Interfaces, DTOs, Use-case modules, Metrics
│   │   ├── MHE.Infrastructure/        # EF Core DbContext, Seeders, Plant Catalogs, Workers, Repos, Security
│   │   └── MHE.API/                   # Program.cs, Middleware, Hubs, Controllers, appsettings.*.json
│   └── tests/
│       ├── MHE.UnitTests/             # 55 unit tests (A*, Kalman, HMM/Viterbi, StateMachine, OTP, Dispatch, etc.)
│       └── MHE.IntegrationTests/      # 26 end-to-end & PostgreSQL integration tests
├── infrastructure/
│   ├── docker-compose.yml             # PostGIS 17, Redis 7, MHE.API container
│   ├── Dockerfile.backend             # Multi-stage .NET 10 SDK -> ASP.NET Core 10 runtime
│   ├── nginx/
│   └── scripts/backup-restore-postgres.ps1
├── shared/                            # Shared TS contracts + CSV/JSON templates
├── docs/                              # Architecture & Phase 1-12 docs + REPLICATION-BLUEPRINT.md
├── render.yaml                        # Render Blueprint (mhe-postgres + mhe-api web service)
└── README.md
```

### 1.2 Exact Technology & Package Bill of Materials

| Layer | Technology | Exact Packages / Versions (from `.csproj` & `package.json`) |
|---|---|---|
| **Backend Runtime** | ASP.NET Core `.NET 10` (`net10.0`) | `Microsoft.NET.Sdk.Web` / `Microsoft.NET.Sdk` |
| **API & Versioning** | REST + OpenAPI + Health Checks | `Asp.Versioning.Mvc` `8.1.1`, `Asp.Versioning.Mvc.ApiExplorer` `8.1.1`, `Swashbuckle.AspNetCore` `10.1.5`, `AspNetCore.HealthChecks.NpgSql` `9.0.0` |
| **Logging** | Structured JSON console logging | `Serilog.AspNetCore` `9.0.0`, `Serilog.Formatting.Compact` `3.0.0` |
| **ORM & Database** | EF Core + PostgreSQL (+ optional PostGIS) | `Npgsql.EntityFrameworkCore.PostgreSQL` `10.0.4`, `Microsoft.EntityFrameworkCore.Design` `10.0.15` |
| **Caching & Backplane** | In-memory cache + optional Redis | `Microsoft.Extensions.Caching.Memory` `10.0.15`, `StackExchange.Redis` `2.10.1`, `Microsoft.AspNetCore.SignalR.StackExchangeRedis` `10.0.15` |
| **CSV & Enterprise Tokens** | CSV imports & JWT validation | `CsvHelper` `33.0.1`, `Microsoft.IdentityModel.JsonWebTokens` `8.6.1`, `Microsoft.IdentityModel.Tokens` `8.6.1` |
| **Frontend Portals (×2)** | Angular 19 Standalone + Signals + RxJS | `@angular/core` `^19.2.0`, `@angular/router` `^19.2.0`, `@angular/forms` `^19.2.0`, `rxjs` `~7.8.0`, `zone.js` `~0.15.0`, `typescript` `~5.7.2` |
| **Maps & Real-Time UI** | Leaflet + SignalR JS client | `leaflet` `^1.9.4`, `@types/leaflet` `^1.9.23`, `@microsoft/signalr` `^11.0.0` |

---

## 2. Clean Architecture & Layer Responsibilities

Dependency direction is strictly inward: `MHE.API -> MHE.Infrastructure -> MHE.Application -> MHE.Domain` (with `MHE.API` also referencing `MHE.Application` and `MHE.Domain`).

1. **`MHE.Domain`** (zero NuGet dependencies):
   - `Common/BaseEntities.cs`: `EntityBase` (`Guid Id`) and `IFactoryOwnedEntity` (`Guid FactoryId`).
   - `Common/GeoMath.cs`: WGS84 bounds checking (`IsValidCoordinate`), Haversine distance (`EarthRadiusMeters = 6_371_000.0`), bounding box calculation, bearing/angular diff, segment orthogonal projection, `ComputePolylineProgress`, and tangent-plane meter transforms (`ToLocalMeters` / `FromLocalMeters`).
   - `Entities/*.cs`: All 34 domain entities.
   - `Enums/DomainEnums.cs`: All enums plus `ToSnakeUpper()` / `TryParseSnake<TEnum>()`.
   - `StateMachine/BookingStateMachine.cs`: Authoritative state transition table (`AllowedTransitions`), terminal/occupying/cancellable sets, and `ValidateTransition`.
   - `Routing/`: `RoadGraphModels.cs`, `RoadGraphBuilder.cs`, `RoadNetworkSnapper.cs`, `AStarRoutingEngine.cs`.
   - `Tracking/`: `KalmanGpsFilter2D.cs`, `HmmMapMatcher.cs`.

2. **`MHE.Application`**:
   - `Common/Interfaces.cs`: `ICurrentFactoryContext`, `IClock`, `IContextTokenService`, `IAuditLogger`, `IIdempotencyService`, `IDispatchWakeupSignal`, `IRealtimeNotifier`, `MheMetrics`.
   - `DTOs/*.cs`: All API & SignalR record contracts (`BookingDtos`, `DriverDtos`, `FactoryAndCatalogDtos`, `ImportDtos`, `RoutingDtos`, `TrackingDtos`, `VerificationDtos`, `AdminOperationsDtos`, `Phase9ValidationAndPilotDtos`).
   - `Modules/`: Business orchestration for `Bookings`, `Dispatch`, `Assignment`, `Drivers`, `Factories`, `Mhe`, `Routing`, `Tracking`, `Verification`, `Imports`, `Validation`, `Admin`, `Analytics`, `Integrations`.

3. **`MHE.Infrastructure`**:
   - `DependencyInjection.cs`: Registers options bindings (`ContextAuthOptions`, `DispatchOptions`, `TrackingOptions`, `OtpSecurityOptions`, `EnterpriseAuthOptions`, `EnterpriseIntegrationsOptions`), `MheDbContext`, repositories, singleton tracking/routing math engines, `DynamicDispatchWorker`, `ProductionSafetyValidatorHostedService`, and `PostgresConnectionHelper`.
   - `Persistence/MheDbContext.cs` & `Configurations/*.cs` & `Migrations/`: Snake_case relational schema, JSONB columns, composite `(factory_id, id)` foreign keys, check constraints, and 7 EF Core migrations.
   - `Persistence/MheCatalogSeeder.cs`, `PlantFleetCatalog.cs`, `PlantRoadNetworkCatalog.cs`: Startup deterministic plant catalog & road graph sync.
   - `BackgroundJobs/DynamicDispatchWorker.cs`: `BackgroundService` combining `Channel<Guid>` immediate T=0 dispatch + 1-second `PeriodicTimer` sweep for scheduled release and 13-second radius expansion.
   - `Security/ContextTokenService.cs` & `OtpDisplayVault.cs`: HMAC context token issuance/verification and in-memory User-only OTP vault.
   - `Repositories/*.cs` & `Integrations/`: PostgreSQL SQL/EF repositories + OIDC / HTTP / Sandbox integration adapters.

4. **`MHE.API`**:
   - `Program.cs`: Kestrel `PORT` binding for Render, Serilog `CompactJsonFormatter`, API versioning (`v1`), Swagger, dynamic CORS (`Cors:AllowedOrigins` + `Cors:AllowedOriginsCsv`), Partitioned Rate Limiters, Health Checks (`/health`, `/health/live`, `/health/ready`), Controllers, SignalR Hubs, and optional startup migrate + seed.
   - `Middleware/ApiMiddleware.cs`: Correlation IDs, global ProblemDetails error mapping, and `FactoryContextAuthorizationMiddleware`.

---

## 3. Open-Access Context, No-Login UX & Multi-Factory Tenant Isolation

Both portals have **no username/password login screen**. Access control supports two runtime modes controlled by `ContextAuth:RequireAuthentication`:

### 3.1 Request Resolution Flow (`FactoryContextAuthorizationMiddleware`)

```text
Incoming HTTP / SignalR Request
  ├── Starts with /health, /swagger, /api/v1/open/*, /api/v1/auth/enterprise/{status|exchange}, / or OPTIONS?
  │     └── Bypass auth middleware -> next()
  ├── /api/v1/admin* AND X-Admin-Bootstrap-Key matches ContextAuth:AdminBootstrapKey (FixedTimeEquals)?
  │     └── SetBootstrapAdmin() (SuperAdmin without single factory scope)
  ├── Has Bearer token (or SignalR ?access_token=)?
  │     ├── Valid HmacContextTokenService signature + not expired + exists unrevoked in provisioned_contexts?
  │     │     └── Reject 403 CROSS_FACTORY_ACCESS_DENIED if X-Factory-Id / ?factoryId != token.FactoryId
  │     └── Else if EnterpriseAuth:Enabled and JWT has 3 dot segments -> validate OIDC JWT via OidcExternalIdentityService
  └── No valid token AND ContextAuth:RequireAuthentication == false (OPEN-ACCESS DEFAULT):
        └── TryResolveOpenAccessContextAsync():
              1. Determine role from path or X-Portal-Role / ?portalRole:
                 - /api/v1/admin*, /hubs/tracking, FACTORY_ADMIN -> FactoryAdmin
                 - /api/v1/driver*, /hubs/driver, /api/v1/tracking/location*, DRIVER_PORTAL -> DriverPortal
                 - Otherwise -> UserPortal
              2. Resolve FactoryId from X-Factory-Id / ?factoryId (must be active in factories)
                 or fallback to oldest active Factory (OrderBy(f => f.CreatedAt)).
                 If none exists -> 404 NO_ACTIVE_FACTORY (except hub handshake).
              3. If DriverPortal: resolve DriverId from X-Driver-Id / ?driverId belonging to factory,
                 or fallback to first active driver in DriverAvailabilities (OrderBy DriverCode).
                 If none exists -> 404 NO_ACTIVE_DRIVER.
              4. Populate CurrentFactoryContext & HttpContext.User claims.
```

### 3.2 Multi-Factory Isolation in Database (`MheDbContext`)

Even in open-access mode, every operation is strictly bound to one resolved `ScopedFactoryId`:

1. **Global EF Query Filters**: All 30 `IFactoryOwnedEntity` `DbSet`s enforce:
   ```csharp
   HasQueryFilter(e => !HasActiveFactoryScope || e.FactoryId == ScopedFactoryId)
   ```
2. **Write Barrier (`MheDbContext.SaveChangesAsync`)**: Before saving, checks every `Added`, `Modified`, or `Deleted` `IFactoryOwnedEntity`. Any entity whose `FactoryId != ScopedFactoryId` throws `AppDomainException("CROSS_FACTORY_WRITE_DENIED", ..., 403)`.
3. **Database Composite Foreign Keys**: Cross-entity foreign keys (e.g., `bookings -> mhe_assets`, `booking_locations -> factory_locations`, `factory_road_edges -> factory_road_nodes`, `driver_availability -> mhe_assets`) target alternate keys `(factory_id, id)` so PostgreSQL itself makes cross-factory joins impossible.

> **Security Limitation & Future Auth Upgrade:** Open-Access mode (`RequireAuthentication = false`) intentionally trusts terminal headers (`X-Factory-Id`, `X-Driver-Id`, `X-Portal-Role`) in closed factory networks / demos and is **not** meant to imply public internet authentication. To enforce cryptographic device tokens + OIDC without redesigning business modules, set `ContextAuth__RequireAuthentication=true`, `MHE_AUTH_REQUIRED=true` on Vercel, and configure `ContextAuth__SigningKey` (>= 32 chars), `ContextAuth__AdminBootstrapKey` (>= 16 chars), `Otp__Pepper` (>= 16 chars), or enable `EnterpriseAuth`.

---

## 4. Database Schema & Entity Catalog (`MheDbContext`)

All enums persist as `SNAKE_UPPER` strings via `SnakeUpperEnumConverter<TEnum>` (e.g., `SearchingForDriver` -> `'SEARCHING_FOR_DRIVER'`). PostgreSQL holds **34 tables**:

### 4.1 Core & Tenant Tables

| Table Name | Entity Class | Purpose & Critical Constraints |
|---|---|---|
| `factories` | `Factory` | Root tenant (`code` unique, `name`, `center_latitude`, `center_longitude`, `geofence_radius_meters > 0`, `is_active`, `is_pilot`). |
| `factory_dispatch_configs` | `FactoryDispatchConfig` | 1:1 per factory dispatch/OTP/geofence/deviation policy (`factory_id` unique; checks `initial_radius_meters > 0`, `expansion_interval_seconds > 0`, `otp_ttl_seconds BETWEEN 30 AND 1800`, `pickup_geofence_radius_meters > 0`, `delivery_geofence_radius_meters > 0`). |
| `provisioned_contexts` | `ProvisionedContext` | Hashed (`token_hash` unique) device tokens for strict auth mode (`context_type`, `admin_role`, optional `driver_id`, `is_revoked`, `expires_at`). |
| `data_import_jobs` | `DataImportJob` | Tracks CSV/JSON import runs (`dataset_type`, `format`, `status`, row counts, JSONB `error_summary_json`). |

### 4.2 Campus Locations & Road Graph Tables

| Table Name | Entity Class | Purpose & Critical Constraints |
|---|---|---|
| `factory_locations` | `FactoryLocation` | Named plant bays/docks/warehouses (`(factory_id, code)` unique, `location_type`, WGS84 bounds check `ck_fl_coords`, `is_pickup_allowed`, `is_drop_allowed`, `is_active`). |
| `factory_road_nodes` | `FactoryRoadNode` | Road vertices for intersections & station entries (`(factory_id, node_code)` unique, WGS84 check `ck_frn_coords`, `is_restricted_zone`, `is_active`). |
| `factory_road_edges` | `FactoryRoadEdge` | Weighted road segments (`(factory_id, edge_code)` unique, checks `distance_meters > 0 AND speed_limit_mps > 0 AND start_node_id <> end_node_id`, composite FK `(factory_id, start_node_id/end_node_id)`, `is_one_way`, `road_status`, `is_restricted_zone`, JSONB `allowed_mhe_type_codes`, clearance limits). |

### 4.3 Fleet & Operator Tables

| Table Name | Entity Class | Purpose & Critical Constraints |
|---|---|---|
| `mhe_types` | `MheType` | Equipment categories per factory (`(factory_id, code)` unique, `min_capacity_kg`, `max_capacity_kg`, `default_speed_mps`, `icon_key`). |
| `mhe_assets` | `MheAsset` | Individual MHE units (`asset_number` globally unique, partial unique `current_booking_id WHERE current_booking_id IS NOT NULL`, `operational_status`, `availability_status`, `attributes_json` JSONB, `last_latitude/longitude`, check `ck_ma_op_avail`). |
| `drivers` | `Driver` | Operator master (`driver_code` unique, `display_name`, `badge_number`, `is_active`). |
| `driver_factory_assignments` | `DriverFactoryAssignment` | Scopes a driver to a factory (`(factory_id, driver_id)` unique + alternate key). |
| `driver_availability` | `DriverAvailability` | Live status (`AVAILABLE`, `ON_TRIP`, `ON_BREAK`, `OFFLINE`), `is_online`, `current_mhe_asset_id`, partial unique `current_booking_id`, partial dispatch index (`status = 'AVAILABLE' AND is_online = true AND current_booking_id IS NULL`), spatial coord index. |
| `driver_qualifications` | `DriverQualification` | Maps driver to qualified `mhe_type_id` in factory (`(driver_id, factory_id, mhe_type_id)` unique, `valid_from`, `valid_until`). |

### 4.4 Booking, Dispatch, Tracking & Verification Tables

| Table Name | Entity Class | Purpose & Critical Constraints |
|---|---|---|
| `bookings` | `Booking` | Booking header (`booking_reference` unique, `status`, `booking_type`, `allocated_mhe_asset_id`, `assigned_driver_id`, partial dispatch index `next_radius_expansion_at WHERE status = 'SEARCHING_FOR_DRIVER'`, scheduled release index `scheduled_release_at WHERE status = 'CREATED' AND is_scheduled = true`). |
| `booking_locations` | `BookingLocation` | Pickup (`PICKUP`) and destination (`DROP`) endpoints (`(booking_id, role)` unique, `factory_location_id`, `snapped_node_id`). |
| `booking_assignments` | `BookingAssignment` | Audit of active/completed/cancelled assignments; partial unique `booking_id WHERE assignment_status = 'ACTIVE'` enforces at most 1 active assignment per booking in SQL. |
| `booking_status_history` | `BookingStatusHistory` | Immutable state transition audit log. |
| `booking_driver_notifications` | `BookingDriverNotification` | Tracks which drivers received offers (`(booking_id, dispatch_attempt_number, driver_id)` unique) to prevent duplicate notifications during radius expansion. |
| `tracking_sessions` | `TrackingSession` | Active/closed GPS session per booking + deviation hysteresis state (`consecutive_deviation_count`, `last_deviation_event_at`). |
| `driver_locations` | `DriverLocation` | Append-only telemetry log preserving `raw_*`, `filtered_*` (Kalman), `matched_*` (HMM/Viterbi), `matched_edge_id`, `processing_mode`, `pipeline_latency_ms`, and unique `client_point_id` (`WHERE client_point_id IS NOT NULL`) for idempotent offline sync. |
| `routes` | `Route` | Versioned calculated A* routes (`LEG_TO_PICKUP` / `LEG_TO_DESTINATION`), `node_ids_json`, `edge_ids_json`, `polyline_geojson` JSONB, `total_distance_meters`, `estimated_duration_seconds`, `algorithm_identifier`, `route_status`. |
| `delivery_otps` | `DeliveryOtp` | Stores ONLY `otp_salt` + `otp_hash` (never plaintext!), `generation_sequence`, `attempt_count`, `max_attempts`, `expires_at`, `cooldown_until`, `consumed_at`, `superseded_at`, `is_locked`, `locked_until`. |
| `delivery_verifications` | `DeliveryVerification` | Records `PICKUP` and `DELIVERY` verification events (`(booking_id, verification_stage)` unique). |
| `delay_reports` | `DelayReport` | User/Driver/System reported operational issues (`category`, `description`, `dispatcher_notified`). |
| `route_deviation_events` | `RouteDeviationEvent` | Confirmed off-route deviation alerts (`deviation_distance_meters`, coords, `matched_edge_id`). |
| `notifications` | `Notification` | Transient SignalR notification audit log (plaintext OTP replaced with `"[REDACTED]"`). |
| `operational_alerts` | `OperationalAlert` | Deduplicated operational alert tracker (`deduplication_key WHERE status <> 'RESOLVED'`). |
| `pilot_feedbacks` | `PilotFeedback` | Field feedback captured from portals (`category`, `severity`, `status`, `environment_label`). |
| `audit_logs` | `AuditLog` | Compliance audit trail (`actor_type`, `actor_id`, `action`, `outcome`, `correlation_id`, JSONB metadata). |
| `idempotency_records` | `IdempotencyRecord` | Caches HTTP `Idempotency-Key` responses (`(factory_id, operation_name, idempotency_key)` unique, `request_hash`, TTL). |

### 4.5 Enterprise Identity & Integration Tables

- `external_identity_mappings` (`ExternalIdentityMapping`)
- `integration_sync_runs` (`IntegrationSyncRun`)
- `integration_dead_letters` (`IntegrationDeadLetter`)
- `integration_checkpoints` (`IntegrationCheckpoint`)
- `notification_delivery_logs` (`NotificationDeliveryLog`)

### 4.6 EF Core Migrations Chain

1. `20261208032845_InitialCreate`
2. `20261208040539_Phase5RoutingAndTrackingEnhancements`
3. `20261208045749_Phase6PickupOtpAndDeliveryVerification`
4. `20261208050738_Phase7KalmanAndHmmViterbiTracking`
5. `20261208052319_Phase8AdminOperationsAndAlerts`
6. `20261208080113_Phase9PilotAndValidation`
7. `20261208084732_Phase10EnterpriseIntegrations`

---

## 5. Seeded Plant Data & Road Network (`MheCatalogSeeder`)

When `Database:SeedDefaultCatalogOnStartup` is `true`, `MheCatalogSeeder.SeedAsync(db)` runs idempotently on API startup and synchronizes the full plant topology.

### 5.1 Factories & Dispatch Config

All 5 divisions share the Thiruvallur campus origin (`13.09715, 79.90455`, geofence radius `5000 m`), while legacy dummy factories `1`, `2`, `3`, `4` and deprecated category codes (`ORDER_PICKER`, `PALLET_JACK`, `SIDE_LOADER`, `WALKIE_STACKER`, `TUGGER`, `STACKER`) are automatically deactivated/retired on startup.

| Factory Code | Display Name | Initial Seeded Radius Config (`FactoryDispatchConfig`) |
|---|---|---|
| `PT` | `PT` | `InitialRadiusMeters = 100`, `RadiusIncrementMeters = 100`, `ExpansionIntervalSeconds = 13`, `MaxRadiusMeters = 2000` |
| `RI` | `RI` | `DriverHeartbeatTtlSeconds = 86400`, `PickupGeofenceRadiusMeters = 20.0`, `DeliveryGeofenceRadiusMeters = 20.0` |
| `CI` | `CI` | `ArrivalMaxGpsAccuracyMeters = 100.0`, `ArrivalMaxGpsAgeSeconds = 120.0`, `ScheduledReleaseLeadMinutes = 15` |
| `SFO` | `SFO` | `OtpTtlSeconds = 300`, `OtpMaxAttempts = 5`, `OtpResendCooldownSeconds = 30`, `OtpLockoutSeconds = 300` |
| `OTHERS` | `Others` | `RouteDeviationThresholdMeters = 25.0`, `RouteDeviationConsecutivePoints = 3`, `DelayThresholdSeconds = 180.0` |

### 5.2 MHE Categories & 114 Plant Fleet Assets (`PlantFleetCatalog`)

| Category Code | Display Name | Capacity Range (kg) | Default Speed (`m/s`) | Icon Key |
|---|---|---|---|---|
| `FORKLIFT` | Forklift | 1000 – 10000 | 3.5 | `forklift` |
| `BOPT` | BOPT | 500 – 3000 | 2.5 | `pallet-truck` |
| `HIGH_REACH` | High Reach | 500 – 2500 | 3.0 | `reach-truck` |
| `TOW_TRUCK` | Tow Truck | 1500 – 10000 | 3.0 | `forklift` |
| `OTHERS` | Others | 500 – 5000 | 2.5 | `forklift` |

`PlantFleetCatalog.Vehicles` defines **114 equipment assets** (`8784`, `40418`, `WK15661`, `123`, etc.) assigned across `PT`, `RI`, `CI`, `SFO`, and `OTHERS`. For each vehicle, `MheCatalogSeeder` creates:
- One `MheAsset` storing rich metadata in `attributes_json` (`assignedTo`, `supervisor`, `bay`, `deviceImei`, `yearMf`, `movingType`, `make`, `machineModel`, `capacityName`, `vsm`, `nomenclature`, `inTime`, `outTime`, `lastUpdatedTime`), parked initially at its mapped bay coordinates (`ResolveHomeLocation`) or campus center.
- One operator slot `Driver` (`DriverCode = "OP-" + EquipNumber`, `DisplayName = AssignedTo ?? "Operator " + EquipNumber`, `BadgeNumber = EquipNumber`).
- Corresponding `DriverFactoryAssignment`, active `DriverQualification` (`CERT-{EquipNumber}`), and initial `DriverAvailability` (`Offline` until operator checks in via `POST /api/v1/open/driver-checkin`).

### 5.3 All 46 Plant Locations (`PlaceSpecs`)

Seeded into every active factory with code `F{FactoryCode}-{Suffix}` (`01`–`46`), `ZoneName = "Factory Yard"`, `IsPickupAllowed = true`, `IsDropAllowed = true`. Any legacy `"Pain shop"` label in `booking_locations` is automatically normalized to `"Paint Shop"` on startup.

| Suffix | Place Name | Type | Latitude | Longitude | Suffix | Place Name | Type | Latitude | Longitude |
|---|---|---|---|---|---|---|---|---|---|
| `01` | SCRAP YD | Staging | 13.098745 | 79.902582 | `24` | LPG | Staging | 13.096257 | 79.903402 |
| `02` | RI ENG YD | Staging | 13.099076 | 79.905817 | `25` | TOOLS | Staging | 13.096323 | 79.904898 |
| `03` | HEX YD 2 | Staging | 13.098770 | 79.903700 | `26` | Hourly Patrol, Whistle | Staging | 13.099093 | 79.906944 |
| `04` | PT YD | Staging | 13.098761 | 79.904062 | `27` | PT Warehouse | Warehouse | 13.099269 | 79.903978 |
| `05` | HEX FG | Staging | 13.097007 | 79.901743 | `28` | Paint Shop | AssemblyLine | 13.095933 | 79.903570 |
| `06` | OHT FG | Staging | 13.095743 | 79.902988 | `29` | Bay-1 | Bay | 13.097184 | 79.906012 |
| `07` | TIRE YD | Staging | 13.096329 | 79.905595 | `30` | Bay-2 | Bay | 13.097167 | 79.905741 |
| `08` | FUEL YD | Staging | 13.095911 | 79.906684 | `31` | Bay-3 | Bay | 13.097173 | 79.905481 |
| `09` | BODY YD | Staging | 13.095472 | 79.907421 | `32` | Bay-4 | Bay | 13.097832 | 79.905168 |
| `10` | AMT | AssemblyLine | 13.099123 | 79.903517 | `33` | Bay-5 | Bay | 13.097825 | 79.904907 |
| `11` | BHL | AssemblyLine | 13.097251 | 79.904351 | `34` | Bay-6 | Bay | 13.097053 | 79.904054 |
| `12` | ATP | AssemblyLine | 13.095548 | 79.906360 | `35` | Bay-7 | Bay | 13.097053 | 79.903855 |
| `13` | AFM | AssemblyLine | 13.094473 | 79.907616 | `36` | Bay-8 | Bay | 13.097048 | 79.903632 |
| `14` | PT DOCK | Dock | 13.099108 | 79.904163 | `37` | Bay-9 | Bay | 13.097044 | 79.903475 |
| `15` | SFO DOCK | Dock | 13.099096 | 79.904663 | `38` | Bay-10 | Bay | 13.097044 | 79.903284 |
| `16` | HEX LSC2 DOCK | Dock | 13.098682 | 79.906216 | `39` | Bay-12 | Bay | 13.097100 | 79.902820 |
| `17` | RI LSC1 DOCK | Dock | 13.094099 | 79.905890 | `40` | New Shipment | Dock | 13.095601 | 79.903118 |
| `18` | ILC H2K (North) | Warehouse | 13.099084 | 79.905179 | `41` | Old Shipment | Dock | 13.094468 | 79.907122 |
| `19` | HEX LSC 3 | Warehouse | 13.098278 | 79.903320 | `42` | PT Supermarket | Staging | 13.098084 | 79.903875 |
| `20` | LSC 4 | Warehouse | 13.097241 | 79.902002 | `43` | LSC-1 | Warehouse | 13.094698 | 79.905812 |
| `21` | ILC H2K (West) | Warehouse | 13.096675 | 79.902605 | `44` | LSC-2 | Warehouse | 13.098411 | 79.906035 |
| `22` | ILC H2K (East) | Warehouse | 13.096629 | 79.905800 | `45` | LSC-3 | Warehouse | 13.098146 | 79.903448 |
| `23` | HYD OIL | Staging | 13.096272 | 79.902747 | `46` | LSC-4 | Warehouse | 13.097115 | 79.902643 |

### 5.4 Plant Road Network (`PlantRoadNetworkCatalog`)

Nine polylines (`R01`–`R09`) + 17 cross-road junction edges + 46 degree-1 bay spur edges form a single connected graph. Per operational requirement, directionality and no-truck-zone flags are omitted (`IsOneWay = false`, `RoadStatus = RoadStatus.Open`, `IsRestrictedZone = false`, `AllowedMheTypeCodesJson = null`, `SpeedLimitMps = 4.0`).

| Road ID | Name | Waypoints | Junction Links `(RoadA[idx] <-> RoadB[idx])` |
|---|---|---|---|
| `R01` | Perimeter Road | 25 | `R01[24]<->R02[0]`, `R01[23]<->R02[1]`, `R01[1]<->R02[15]`, `R01[0]<->R02[17]`, `R01[10]<->R03[0]`, `R01[11]<->R03[5]`, `R01[17]<->R04[9]`, `R01[20]<->R06[0]`, `R01[12]<->R09[0]`, `R01[15]<->R09[4]` |
| `R02` | East Internal Road | 18 | Connects north/south perimeter and `R02[9]<->R07[6]` |
| `R03` | West Internal Connector | 6 | Connects SW `R01` and `R03[4]<->R04[0]` |
| `R04` | West North-South Internal Road | 10 | Connects `R03`, `R01`, and `R04[2]<->R05[0]` |
| `R05` | Central Internal Road | 14 | Connects `R04`, `R05[5]<->R06[9]`, `R05[10]<->R07[0]`, `R05[7]<->R08[0]` |
| `R06` | North Central Internal Road | 10 | Central N-S spine between `R01` and `R05` |
| `R07` | East Central Connector 1 | 7 | Connects `R05`, `R02`, and `R07[5]<->R08[4]` |
| `R08` | East Central Connector 2 | 5 | Upper dock spur between `R05` and `R07` |
| `R09` | Testing Road | 5 | West spur `R01[12]` to `R01[15]` |

**Station Spur Rule:** Each of the 46 `FactoryLocation` bays gets one `StationEntry` node (`F{Code}-RN-{Suffix}`) and a **single degree-1 `DockApron` edge** (`F{Code}-RE-ST-{Suffix}`) to its nearest road vertex on `R01`–`R09`, preventing A* from shortcutting through indoor bays.

---

## 6. Core Backend Algorithms & Booking Lifecycle

### 6.1 Booking State Machine (`BookingStateMachine`)

```mermaid
stateDiagram-v2
  [*] --> CREATED: Scheduled booking (> lead window)
  [*] --> SEARCHING_FOR_DRIVER: Immediate / due Scheduled booking
  CREATED --> SEARCHING_FOR_DRIVER: Scheduled release window reached
  CREATED --> CANCELLED
  CREATED --> EXPIRED
  SEARCHING_FOR_DRIVER --> ACCEPTED: Driver atomic accept
  SEARCHING_FOR_DRIVER --> DRIVER_NOT_FOUND: Max radius reached (if UnlimitedSearch=false)
  DRIVER_NOT_FOUND --> SEARCHING_FOR_DRIVER: Retry search
  SEARCHING_FOR_DRIVER --> CANCELLED
  ACCEPTED --> EN_ROUTE_TO_PICKUP: Start pickup route
  ACCEPTED --> ARRIVED_AT_PICKUP
  EN_ROUTE_TO_PICKUP --> ARRIVED_AT_PICKUP: Driver within 20m geofence
  ARRIVED_AT_PICKUP --> OTP_PENDING: CSPRNG 6-digit OTP generated (same tx)
  OTP_PENDING --> PICKUP_VERIFIED: Valid OTP verified
  PICKUP_VERIFIED --> EN_ROUTE_TO_DESTINATION: Destination A* route computed
  EN_ROUTE_TO_DESTINATION --> ARRIVED_AT_DESTINATION: Driver within 20m drop geofence
  ARRIVED_AT_DESTINATION --> COMPLETED: Driver / Employee confirmation
  EN_ROUTE_TO_DESTINATION --> COMPLETED: Driver completeDelivery (when EmployeeConfirm=false)
```

Guard rules in `BookingStateMachine.ValidateTransition`:
- Any transition into `EN_ROUTE_TO_DESTINATION`, `ARRIVED_AT_DESTINATION`, or `COMPLETED` requires `pickupVerifiedAt != null` (`409 PICKUP_NOT_VERIFIED`).
- Direct `EN_ROUTE_TO_DESTINATION -> COMPLETED` is rejected (`409 EMPLOYEE_CONFIRMATION_REQUIRED`) if `RequireEmployeeDeliveryConfirmation == true`.
- Pre-pickup cancellable states (`PrePickupCancellableStatuses`): `Created`, `SearchingForDriver`, `DriverNotFound`, `Accepted`, `EnRouteToPickup`, `ArrivedAtPickup`, `OtpPending`.

### 6.2 Dynamic 13-Second Expanding-Radius Dispatch

- **Immediate Trigger (`T = 0 s`)**: `BookingService.CreateBookingAsync` queues `bookingId` into `IDispatchWakeupSignal` (`Channel<Guid>`). `DynamicDispatchWorker` wakes immediately and executes `ProcessImmediateSweepAsync(bookingId)` at `InitialRadiusMeters` (`100 m`).
- **Scheduled Bookings**: Stored as `CREATED` with `ScheduledReleaseAt = max(now, ScheduledStartAt - ScheduledReleaseLeadMinutes (15m))`. Before creating a scheduled booking, `BookingService` verifies overlapping active + scheduled bookings during `[ScheduledStartAt, ScheduledStartAt + Duration]` are strictly fewer than `Min(operationalAssets, qualifiedDrivers)` (`409 SCHEDULE_CONFLICT`).
- **Periodic Expansion (`1 s` poll -> `13 s` steps)**: `DynamicDispatchWorker` ticks every 1 second via `PeriodicTimer(1s)`, releases due scheduled bookings (`FOR UPDATE SKIP LOCKED`), and claims bookings where `status = 'SEARCHING_FOR_DRIVER' AND next_radius_expansion_at <= utcNow` (`LIMIT 50`).
- **Continuous Radius Mode**: When `Dispatch:UnlimitedSearchUntilAccepted` is `true` (default in `appsettings.json`), once `targetRadius` reaches `MaxRadiusMeters` (`2000 m`), dispatch clamps at `2000 m` and keeps polling every `13 s` until a driver checks in/accepts or the user cancels, instead of expiring with `DRIVER_NOT_FOUND`.
- **Geospatial & Eligibility Query (`DispatchRepository.FindEligibleDriversAsync`)**:
  - Uses PostGIS `ST_DWithin` / `ST_Distance` on EPSG:4326 geography if `PostGisCapabilityProbe` detects PostGIS; otherwise computes a metric bounding box + exact SQL Haversine formula (`6371000.0`).
  - Driver must: belong to active `DriverFactoryAssignment`, have `status = 'AVAILABLE'`, `is_online = true`, `current_booking_id IS NULL`, valid heartbeat (`last_heartbeat_at >= now - DriverHeartbeatTtlSeconds`), active non-expired `DriverQualification` for `MheTypeId`, no conflicting active `BookingAssignment`, and an available operational compatible `MheAsset` (checked-out or pool).
  - Deduplicates via `booking_driver_notifications` `(booking_id, dispatch_attempt_number, driver_id)` so previously notified drivers are not spammed on subsequent expansions unless `ReNotifyAfterRejection = true`.

### 6.3 Atomic Booking Acceptance (`AtomicBookingAcceptanceRepository`)

Prevents race conditions under concurrent driver accepts using PostgreSQL row locks in canonical order inside `IsolationLevel.ReadCommitted`:
1. Lock booking row: `SELECT * FROM bookings WHERE id = @bookingId AND factory_id = @factoryId FOR UPDATE` -> fail `409 BOOKING_ALREADY_ASSIGNED` if not `SEARCHING_FOR_DRIVER`.
2. Lock driver availability row: `SELECT * FROM driver_availability ... FOR UPDATE` -> fail `409 DRIVER_NOT_AVAILABLE` if offline/occupied.
3. Verify active qualification & notification exists (and was not rejected).
4. Lock MHE asset: prefer driver's currently checked-out asset (`CurrentMheAssetId`) if compatible (`mhe_type_id`, `OPERATIONAL`, `current_booking_id IS NULL`, capacity); otherwise lock first available pool asset (`FOR UPDATE SKIP LOCKED LIMIT 1`).
5. Atomically update booking (`ACCEPTED`), insert `BookingAssignment` (`ACTIVE`), mark asset `ALLOCATED`, mark driver `ON_TRIP`, supersede competing `PENDING` driver notifications (`SUPERSEDED`), and write `BookingStatusHistory`.
6. Outside the lock, compute the initial A* `LEG_TO_PICKUP` route, notify losers (`BookingOfferClosed`), and notify the user (`BookingAccepted`).

### 6.4 From-Scratch A\* Shortest-Path Engine (`AStarRoutingEngine`)

1. **Graph Build (`RoadGraphBuilder.Build`)**: Keeps active in-factory nodes with valid WGS84 coordinates, deduplicates edges keeping the shortest open edge, excludes loop edges (`start == end`), and expands non-one-way edges into bidirectional `DirectedRoadEdge` adjacency lists.
2. **Snapping (`RoadNetworkSnapper`)**: Associates origin and destination coordinates with navigable candidate road edges & sub-segment projection `FractionT`, falling back cleanly or failing with `NO_VALID_ROUTE` (`422`) when disconnected/restricted.
3. **PriorityQueue Search**: Evaluates `f(n) = g(n) + h(n)` using .NET `PriorityQueue<Guid, double>` with a `virtualGoalId` (`Guid.Empty`) handling mid-edge destination exits and direct same-edge sub-segments (`TryBuildSameEdgeRoute`):
   - **ShortestDistance mode** (`ASTAR_HAVERSINE_V1`): `edgeCost = edge.DistanceMeters`, `h(n) = GeoMath.HaversineMeters(n, goal)` (admissible & consistent).
   - **FastestTime mode** (`ASTAR_TRAVEL_TIME_V1`): `edgeCost = distance / min(edge.SpeedLimitMps, mheSpeed)`, `h(n) = HaversineMeters(n, goal) / max(graph.MaxSpeedLimitMps, mheSpeed)`.
4. Respects edge `RoadStatus.Open`, `!IsRestrictedZone`, `AllowedMheTypeCodes`, `MaxWeightKg`, `MaxHeightMeters`, and `MaxWidthMeters`. Never returns a synthetic straight line if unreachable.

### 6.5 GPS Pipeline: Kalman Filter, HMM/Viterbi, ETA & Deviation

```text
Raw GPS Point (lat, lon, accuracy, speed, heading, clientTimestampUtc)
  -> 1. Input Validation & ClientPointId Deduplication (TrackingIngestionService)
  -> 2. Out-of-order check (advanceLiveState = entityTs >= currentNewestKnownTimestamp)
  -> 3. 2D Constant-Velocity Kalman Filter (KalmanGpsFilter2D)
  -> 4. Sliding-Window HMM + Viterbi Map Matcher (HmmMapMatcher)
  -> 5. Append-only DriverLocation persistence (raw, filtered, matched kept separately)
  -> 6. Polyline-progress ETA Calculation (EtaCalculatorService)
  -> 7. Hysteresis Route Deviation Evaluation + Auto-Recalculation (RouteDeviationDetector)
  -> 8. Throttled SignalR Broadcast (DriverLocationUpdated, RouteUpdated, RouteDeviationDetected)
```

Exact mathematical details & configurable parameters (`Tracking` section in `appsettings.json`):
- **Kalman Filter (`KalmanGpsFilter2D`)**:
  - Tangent-plane metric state vector $\mathbf{x} = [x, y, v_x, v_y]^T$ relative to filter origin (`KalmanDriverState`).
  - Resets if interval `dt > ResetTimeoutSeconds` (`60.0 s`) or `dt <= 0`.
  - Process noise acceleration `KalmanProcessNoiseAccelMps2 = 0.85 m/s²`, measurement std clamped to `[4.0 m, 80.0 m]`, adaptive maneuver inflation when 2+ consecutive aligned innovations exceed `normInnovSq > 6.0` vs extreme single-spike attenuation (`normInnovSq > 20.0`), velocity clamped at `MaxSpeedMps = 20.0`, numerically stable **Joseph-form covariance update**.
- **HMM + Viterbi Map Matching (`HmmMapMatcher`)**:
  - Candidate radius `clamp(max(45.0, accuracy * 2), 45.0, 75.0)` m (`HmmCandidateRadiusMeters = 45.0`, `HmmMaxSnapDistanceMeters = 75.0`).
  - **Emission probability**: Gaussian perpendicular distance term (`HmmSigmaZMeters = 12.0 m`) + cosine heading alignment penalty when moving (`HeadingWeightLogProb = 1.0`).
  - **Transition probability**: Exponential model comparing shortest directed road distance vs great-circle displacement (`|routeDist - gcDist| / BetaMeters`, `HmmBetaMeters = 18.0 m`).
  - **Viterbi decode**: Sliding window of `HmmViterbiWindowSize = 8` slices in log space (`NegativeInfinityFloor = -1e9`), marking `IsLowConfidence` below `HmmLowConfidenceThreshold = 0.35`.
  - Delayed offline backfill points (`!advanceLiveState`) bypass live filter state mutation (`HMM_BACKFILL` / `RAW_BACKFILL`).
- **ETA (`EtaCalculatorService`)**: Projects driver position onto `activeRoute.Polyline` (`GeoMath.ComputePolylineProgress`), computes segment-by-segment remaining travel duration using edge speed limits capped by MHE speed, and returns explicit status (`ARRIVED` within `15.0 m`, `STALE_LOCATION` > `30 s`, `PROVISIONAL_LOW_ACCURACY` > `120 m`, `STATIONARY` < `0.25 m/s`, or live ETA).
- **Deviation (`RouteDeviationDetector`)**: Ignores samples with `AccuracyMeters > 35.0 m`, triggers off-route after `RouteDeviationConsecutivePoints` (`3`) samples beyond `RouteDeviationThresholdMeters` (`25.0 m`) + accuracy margin (`<= 15.0 m`), enforces `30.0 s` cooldown hysteresis (`RouteDeviationCooldownSeconds`), logs `RouteDeviationEvent`, raises `OperationalAlert`, and automatically recalculates the A* route.

### 6.6 Secure Pickup OTP & Delivery Completion (`VerificationRepository`, `OtpCryptoService`)

1. **Pickup Arrival (`POST /api/v1/driver/bookings/{id}/arrive-pickup`)**: Validates recent GPS (`ArrivalMaxGpsAgeSeconds = 120 s`), accuracy (`<= 100 m`), active driver + MHE allocation (`driverAvail.CurrentMheAssetId == booking.AllocatedMheAssetId`), and `HaversineMeters(driver, pickup) <= 20.0 m` (`422 OUTSIDE_PICKUP_GEOFENCE`).
2. **OTP Generation (`OtpCryptoService`)**: Generates CSPRNG 6-digit code (`RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6")`) + 16-byte random hex salt, stores `HMACSHA256(SHA256("mhe-otp-hmac-v1:" + Pepper), $"{bookingId:N}:{salt}:{otp}")`.
3. **Channel Isolation**: Plaintext OTP is held only in `OtpDisplayVault` (in-memory) and pushed exclusively to SignalR `BookingHub` group `booking:{bookingId}` + `GET /api/v1/bookings/{id}/pickup-otp`. Notification audit records store `"[REDACTED]"`; `DriverHub` and Driver DTOs (`ToDriverSafeDto`) never include OTP fields.
4. **Verification & Lockout (`POST /api/v1/driver/bookings/{id}/verify-otp`)**: Constant-time hash compare (`FixedTimeEquals`), `OtpTtlSeconds = 300`, `OtpMaxAttempts = 5` before temporary lock (`OtpLockoutSeconds = 300`), `OtpResendCooldownSeconds = 30`. On success, sets `PickupVerifiedAt`, inserts `DeliveryVerification(Pickup)`, transitions to `EN_ROUTE_TO_DESTINATION`, recalculates A* `LEG_TO_DESTINATION`, and broadcasts `PickupVerified` + `DestinationRouteAvailable`.
5. **Delivery Completion (`POST /api/v1/driver/bookings/{id}/deliver`)**: Enforces `pickupVerifiedAt != null`, driver + MHE match, GPS freshness/accuracy, and `HaversineMeters(driver, drop) <= 20.0 m` (`422 OUTSIDE_DELIVERY_GEOFENCE`). Inside transaction: closes tracking session, releases `DriverAvailability` (`AVAILABLE`, `CurrentBookingId = null`) and `MheAsset` (`AVAILABLE`, updated coords), sets `BookingStatus.Completed` (or `ArrivedAtDestination` if `RequireEmployeeDeliveryConfirmation = true`), and notifies all portals (`DeliveryCompleted`).

---

## 7. Complete REST API & SignalR Contract

### 7.1 HTTP Middleware Pipeline & Rate Limits (`Program.cs`)

Execution order: `CorrelationIdMiddleware` (`X-Correlation-Id`) -> `GlobalExceptionMiddleware` (`application/problem+json` with `errorCode` + `traceId`) -> `SerilogRequestLogging` -> optional Swagger -> `MhePortals` CORS -> `FactoryContextAuthorizationMiddleware` -> `RateLimiter` (`GlobalLimiter`: 300 req / 10s sliding; `otp-verify`: 20 / 1m; `otp-resend`: 10 / 1m).

### 7.2 REST Endpoints (`/api/v1/...`)

| Group / Prefix | Endpoint | Purpose |
|---|---|---|
| **Health** | `GET /health`, `/health/live`, `/health/ready` | Liveness & readiness (PostgreSQL NpgSql check + dispatch worker/integration health). |
| **Open Access** (`/open`) | `GET /bootstrap?factoryId=` | Returns active factories, active MHE types, 114 MHE assets (`AttributesJson`), & drivers when Open Access is enabled. |
| | `POST /driver-checkin` | Checks driver (`OP-{EquipNumber}`) into selected factory + MHE asset, transitions availability to `AVAILABLE`, wakes searching bookings. |
| **Factory & MHE** | `GET /factory/context`, `/factory/locations?search=&role=`, `/factory/roads` | Authorized factory metadata, dispatch config, 46 campus locations, and `R01`–`R09` road segments for map overlays. |
| | `GET /mhe/types`, `GET /mhe/availability` | Equipment categories + live counts; scheduled time-window vehicle availability search. |
| **Bookings (User)** | `POST /bookings` (`Idempotency-Key`), `GET /bookings`, `GET /bookings/{id}` | Create immediate/scheduled booking (triggers T=0 dispatch), list factory ledger, get full booking detail (incl. user-only OTP). |
| | `GET /bookings/{id}/available-vehicles` | Returns currently available factory vehicles of requested MHE type & capacity sorted by distance to pickup. |
| | `POST /bookings/{id}/cancel`, `/retry`, `/reports` | Pre-pickup cancel, retry dispatch, user issue report (`DRIVER_LATE`, `WRONG_ROUTE`, `NOT_MOVING`, `OTHER`). |
| | `GET /bookings/{id}/pickup-otp`, `POST /bookings/{id}/resend-otp`, `/confirm-delivery` | User-only OTP retrieval/reissue (`otp-resend` rate limit) and optional employee delivery confirmation. |
| **Driver** (`/driver`) | `GET /profile`, `PUT /availability`, `GET /requests/pending` | Driver profile + checked-out asset, status toggle, pending offers. |
| | `POST /driver/bookings/{id}/accept` (`Idempotency-Key`), `/reject` | Atomic booking claim + initial A* `LEG_TO_PICKUP` route, or rejection with reason. |
| | `POST /driver/bookings/{id}/start-pickup-route`, `/arrive-pickup`, `/verify-otp`, `/arrive-destination`, `/deliver`, `/reports` | Full pickup -> 20m geofence OTP -> destination -> delivery lifecycle & issue reporting. |
| **Tracking** (`/tracking`) | `POST /location` (`/locations`), `POST /location/batch` (`/locations/batch`) | Single or offline-buffered (max 500 points, idempotent) GPS ingestion through Kalman + HMM/Viterbi + ETA + deviation. |
| | `GET /tracking/bookings/{id}` (`/latest`), `/history?limit=` | Latest processed driver telemetry + ETA + active route; full location history. |
| **Routes** (`/routes`) | `GET /routes/bookings/{id}/active`, `POST .../calculate`, `.../recalculate`, `GET /routes/{routeId}` | Query, compute, or recalculate A* routes. |
| **Feedback & Enterprise** | `POST /feedback`, `GET /feedback/mine`, `GET /auth/enterprise/status`, `POST /auth/enterprise/exchange`, `/logout` | Pilot feedback capture + OIDC token exchange/session revocation. |
| **Admin APIs** (`/admin/*`) | Import, Provisioning, Fleet/Location/Road CRUD, Alerts, Analytics/Forecast, Integrations | Backend endpoints protected by `X-Admin-Bootstrap-Key` or `FactoryAdmin` role (no separate admin SPA deployed). |

### 7.3 SignalR Hubs & Events

| Hub URL | Connection / Auth Groups | Client Methods | Server-to-Client Events |
|---|---|---|---|
| **`/hubs/booking`** | UserPortal (`factory-users:{factoryId}`, `booking:{bookingId}`) | `SubscribeBooking(bookingId)`, `UnsubscribeBooking(bookingId)` | `BookingSearchProgress`, `BookingAccepted`, `NoDriverFound`, `BookingStatusChanged`, `DriverLocationUpdated`, `RouteUpdated`, `RouteDeviationDetected`, `PickupOtpGenerated`, `OtpGeneratedForUser`, `PickupVerificationStatusChanged`, `PickupVerified`, `DestinationRouteAvailable`, `DeliveryCompletionPending`, `DeliveryCompleted` |
| **`/hubs/driver`** | DriverPortal (`driver:{driverId}`, `factory-drivers:{factoryId}`) | `Heartbeat(lat, lon)`, `SendDriverLocation(point)` | `NewBookingRequest`, `BookingOfferClosed`, `BookingStatusChanged`, `DriverLocationUpdated`, `RouteUpdated`, `RouteDeviationDetected`, `PickupVerificationStatusChanged`, `PickupVerified`, `DestinationRouteAvailable`, `DeliveryCompletionPending`, `DeliveryCompleted` *(zero OTP secret events!)* |
| **`/hubs/tracking`** | Dispatcher/User (`factory-dispatchers:{factoryId}`, `tracking:{bookingId}`) | `SubscribeTracking(bookingId)` | `BookingRejected`, `DriverLocationUpdated`, `RouteUpdated`, `RouteDeviationDetected`, `PickupVerified`, `DestinationRouteAvailable`, `DeliveryCompletionPending`, `DeliveryCompleted`, `OperationalAlertRaised`, `OperationalAlertUpdated` |

---

## 8. User Portal Blueprint (`user-portal/`)

Independent Angular 19 workspace (`ng serve` port `4200`, `npm run prebuild` writes `public/runtime-config.js` setting `window.__MHE_PORTAL_CONFIG__`).

- **Routes (`app.routes.ts`)**:
  - `''` -> `HomeBookingComponent`
  - `'bookings/:id/dispatch'` -> `DispatchSearchComponent`
  - `'bookings/:id/track'` -> `LiveTrackingComponent`
  - `'history'` -> `BookingHistoryComponent`
- **State & Auth (`FactoryContextStore`, `factoryContextInterceptor`, `UserSignalRService`)**:
  - Injects `X-Portal-Role: USER_PORTAL`, `X-Factory-Id`, and (when `authRequired()`) `Authorization: Bearer ...`.
  - Top bar (`AppComponent`) renders `CAT MHE`, factory selector pills (`PT`, `RI`, `CI`, `SFO`, `Others`), and SignalR live connectivity badge.
- **Screen Specs**:
  1. **Home Booking (`HomeBookingComponent`)**: Clean form with zero map clutter — Factory selector (`Search Vehicles in Factory`), MHE Category dropdown (`Forklift`, `BOPT`, `High Reach`, `Tow Truck`, `Others`), Pickup & Drop dropdowns loaded from factory locations (shared 46 campus points), `Book Now` / `Schedule Later` toggle, **Search Available Vehicles** action (`GET /mhe/availability`), optional required load (kg) & notes, and submit.
  2. **Rapido/Uber Dispatch Radar (`DispatchSearchComponent`)**: Displays pickup -> destination header + shimmer bar, full-width `FactoryMapComponent` showing all `R01`–`R09` roads, expanding yellow search circle (`[searchRadiusMeters]`), CSS 3-wave concentric radar pulse (`mheRadarWave`), and live `#AssetNumber` vehicle pins fetched from `GET /bookings/{id}/available-vehicles`. Automatically navigates to `/bookings/:id/track` upon SignalR `BookingAccepted`!
  3. **Uber-Style Live Tracking (`LiveTrackingComponent`)**: Interactive `FactoryMapComponent` with A* route polyline, moving animated `mhe-live-driver` beacon + heading vector, floating map ETA chip (`Arrives ...`), right-hand dark-hero Uber card (`MHE Asset`, `Capacity`, `Category`, `Operator`, vertical pickup/drop timeline, `Estimated Arrival Time`), `Cancel Ride` inline confirmation, `Pickup Verification OTP` card (6-digit code + live countdown + `Resend Pickup OTP` cooldown button), `Confirm Delivery Received` card (if policy requires), `Report Operational Issue`, and `MHE DELIVERED SUCCESSFULLY` modal on completion.

---

## 9. Driver Portal Blueprint (`driver-portal/`)

Independent Angular 19 workspace (`ng serve` port `4201`, `npm run prebuild` writes `public/runtime-config.js` setting `window.__MHE_DRIVER_CONFIG__`).

- **Routes (`app.routes.ts`)**: `''` -> `DriverHomeComponent`, `'trip/:bookingId'` -> `ActiveTripComponent`.
- **Offline Queue (`OfflineGpsQueueService`)**: Persists unsent `RecordLocationRequest` objects in IndexedDB (`DB_NAME = 'cat_mhe_driver_offline_db'`, store `'gps_points'`, `keyPath: 'pointId'`, indexed by `clientTimestampUtc`) whenever offline or HTTP fails, and flushes chronological batches (`<= 500` points) automatically on browser `online` event or SignalR `onreconnected`.
- **Single-MHE Check-In (`AppComponent`)**: Lists all 114 plant vehicles from `GET /api/v1/open/bootstrap` with live MHE `#` filter, auto-renders the selected asset's **Fetched Equipment Configuration** (Factory, MHE Type, Capacity, Make/Model, Moving Type, Bay/VSM, Assigned Operator, Supervisor, Device IMEI, Shift Window), and checks in via `POST /api/v1/open/driver-checkin` on **Proceed / Next ->**.
- **Driver Home (`DriverHomeComponent`)**: Simplified layout containing only `Active Trip` banner (if any), **Provisioned Operator** card (`displayName`, `driverCode`, `badgeNumber`, `factoryName`, checked-out MHE asset), **Incoming Booking Requests** (`NewBookingRequest` real-time cards with distance & radius, `Accept Job` + `Decline` with reason pills), and **Recent Assignments** Shift Log.
- **Active Trip & Route Simulator (`ActiveTripComponent` + `DriverMapComponent`)**:
  - Top Pickup/Drop cards, `DriverMapComponent` drawing `R01`–`R09` grey lanes, 46 yellow bay dots, `20 m` green dashed Pickup Geofence / red dashed Drop Geofence circles, A* route polyline (`#1558d6`), and live yellow MHE circleMarker + heading arrow.
  - **Built-in Test Route Simulator (`simulationActive = signal(true)`)**: Toggleable via header pill (`Test Simulation: ON` vs `Live GPS Mode`). When active, steps `18.0 m` every `1100 ms` vertex-by-vertex along `activeRoute().polyline` into `<= 3.0 m` of pickup (`LEG_TO_PICKUP`) or drop (`LEG_TO_DESTINATION`), guards against Kalman SignalR echoes pulling position backward, posts telemetry to `/api/v1/tracking/location`, and updates `.sim-foot` telemetry text (`Simulated MHE inside 20m Pickup Geofence ...` / `... 20m Drop Geofence ...`).
  - Workflow controls: **Arrived at Pickup (Trigger OTP)** -> 6-digit OTP input + countdown + **Verify Pickup OTP** (swaps map to `Shortest Route: Pickup to Drop Location`) -> **Complete Delivery**.

---

## 10. Local Development, Testing & Production Cloud Deployment

### 10.1 Running Locally

**Option A — Docker Compose (`infrastructure/docker-compose.yml`)**:
Starts PostGIS 17 (`127.0.0.1:5432`), Redis 7 (`127.0.0.1:6379`), and `mhe-backend` (`127.0.0.1:5100`). Set required env vars (`POSTGRES_PASSWORD`, `MHE_CONTEXT_SIGNING_KEY`, `MHE_ADMIN_BOOTSTRAP_KEY`, `MHE_OTP_PEPPER`).

**Option B — Native Windows / Local PostgreSQL (`http://localhost:5100`, `:4200`, `:4201`)**:
```powershell
# 1. Start Backend API (appsettings.Development.json sets RequireAuthentication=false, Swagger=true)
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=mhe_booking;Username=postgres;Password=YOUR_PASSWORD"
$env:Database__AutoMigrateOnStartup = "true"
dotnet run --project backend/src/MHE.API/MHE.API.csproj --launch-profile http

# 2. Start User Portal (:4200 -> http://localhost:5100)
cd user-portal; npm install; npm start

# 3. Start Driver Portal (:4201 -> http://localhost:5100)
cd driver-portal; npm install; npm start
```
To generate/apply EF Core migrations manually:
```powershell
$env:MHE_DESIGNTIME_CONNECTION = "Host=localhost;Port=5432;Database=mhe_booking;Username=postgres;Password=YOUR_PASSWORD"
dotnet ef migrations add <MigrationName> --project backend/src/MHE.Infrastructure --startup-project backend/src/MHE.API --output-dir Persistence/Migrations
dotnet ef database update --project backend/src/MHE.Infrastructure --startup-project backend/src/MHE.API
```

### 10.2 Automated Verification Suite & Verified Baseline

```powershell
# Backend build & tests
dotnet build backend\MHE.sln --no-restore
dotnet test backend\tests\MHE.UnitTests\MHE.UnitTests.csproj --no-build
# Verified baseline: Passed: 55, Failed: 0, Skipped: 0

dotnet test backend\tests\MHE.IntegrationTests\MHE.IntegrationTests.csproj --no-build
# Verified baseline: Passed: 26, Failed: 0, Skipped: 0 (uses PostgresTestClusterFixture)

# Driver Portal build & headless unit specs
cd driver-portal; npm run build; npx ng test --watch=false --browsers=ChromeHeadless
# Verified baseline: Executed 12 of 12 SUCCESS

# User Portal build & headless unit specs
cd user-portal; npm run build; npx ng test --watch=false --browsers=ChromeHeadless
# Verified baseline: Executed 10 of 10 SUCCESS
```

### 10.3 Production Deployment (Render + Vercel)

1. **Render (`render.yaml`)**:
   - Provisions `mhe-postgres` + Docker web service `mhe-api` (`./infrastructure/Dockerfile.backend`, context `./backend`, health check `/health/ready`).
   - `Program.cs` binds `0.0.0.0:$PORT`; `PostgresConnectionHelper` converts Render's `postgres://` URI into `NpgsqlConnectionStringBuilder` with `SslMode = Require`.
   - `ProductionSafetyValidatorHostedService` enforces at startup: no wildcard `*` CORS origin, `AllowHs256TestKey = false`, and no `SandboxMock` adapters in Production (plus strong keys if `RequireAuthentication = true`).
   - Required Render Env Vars (`render.yaml`): `Database__AutoMigrateOnStartup=true`, `Database__SeedDefaultCatalogOnStartup=true`, `ContextAuth__RequireAuthentication=false`, `Redis__Enabled=false`, `Swagger__Enabled=false`, `Cors__AllowedOriginsCsv=https://mhe-user-portal.vercel.app,https://mhe-driver-portal.vercel.app`.
2. **Vercel (2 Separate Projects)**:
   - Project 1 Root Directory: `user-portal` | Output: `dist/user-portal/browser` | Env Var: `MHE_API_URL=https://mhe-api.onrender.com`
   - Project 2 Root Directory: `driver-portal` | Output: `dist/driver-portal/browser` | Env Var: `MHE_API_URL=https://mhe-api.onrender.com`
   - Each portal's `vercel.json` serves `runtime-config.js` with `Cache-Control: no-store, max-age=0` and rewrites Angular routes to `/index.html`.
