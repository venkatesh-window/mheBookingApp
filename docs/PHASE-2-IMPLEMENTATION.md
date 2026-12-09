# Phase 2 Implementation Summary — Database & Backend Foundation

## 1. Completed Scope

Phase 2 establishes the `.NET 10` Clean Architecture Modular Monolith (`backend/MHE.sln`), PostgreSQL 18 schema & EF Core migrations, factory-level tenant isolation, signed provisioned context authentication (zero username/password login), CSV & JSON import pipelines, SignalR real-time hub foundations, and automated unit + PostgreSQL integration tests.

---

## 2. Solution & Project Structure (`backend/`)

- **`MHE.Domain`**: Zero external dependencies. Contains base entities, `IFactoryOwnedEntity`, `GeoMath` (`HaversineMeters`, bounding box), all domain enums with canonical snake-upper mapping (`EnumFormatExtensions.ToSnakeUpper`), all 28 domain entities, `BookingStateMachine`, and `RoadGraphModels`.
- **`MHE.Application`**: Use-case services and repository interfaces across bounded modules (`Factories`, `Mhe`, `Drivers`, `Bookings`, `Dispatch`, `Assignment`, `Routing`, `Tracking`, `Notifications`, `Imports`, `Audit`), plus strict segregation of User-safe vs. Driver-safe DTOs (`BookingMapper`).
- **`MHE.Infrastructure`**: `MheDbContext`, `SnakeUpperEnumConverter<TEnum>`, composite factory-ownership entity configurations, EF Core initial migration (`20261208032845_InitialCreate.cs`), HMAC-SHA256 `HmacContextTokenService`, `CurrentFactoryContext`, repositories (`FactoryRepository`, `MheRepository`, `DriverRepository`, `BookingRepository`, `DispatchRepository`, `AtomicBookingAcceptanceRepository`, `FactoryRoadGraphRepository`, `ImportPersistenceRepository`, `TrackingRepository`), `PostGisCapabilityProbe`, and `DynamicDispatchWorker`.
- **`MHE.API`**: `CorrelationIdMiddleware`, `GlobalExceptionMiddleware` (RFC 7807 `ProblemDetails`), `FactoryContextAuthorizationMiddleware`, versioned v1 REST controllers, `BookingHub` (`/hubs/booking`), `DriverHub` (`/hubs/driver`), `TrackingHub` (`/hubs/tracking`), `SignalRRealtimeNotifier`, Swagger/OpenAPI (`/swagger`), Serilog compact JSON logging, CORS for `user-portal` (`:4200`) and `driver-portal` (`:4201`), and health checks (`/health/live`, `/health/ready`).
- **`tests/MHE.UnitTests` & `tests/MHE.IntegrationTests`**: Unit tests and real PostgreSQL 18 + ASP.NET Core `WebApplicationFactory` + SignalR `HubConnection` integration tests.

---

## 3. Database Schema & Factory Isolation Guarantees

- Initial EF Core migration `backend/src/MHE.Infrastructure/Persistence/Migrations/20261208032845_InitialCreate.cs` creates all 28 normalized tables documented in `docs/ER-DIAGRAM.md`.
- **Composite Factory Ownership Keys**: Parent tables (`factory_locations`, `factory_road_nodes`, `mhe_types`, `mhe_assets`, `driver_factory_assignments`, `bookings`, `tracking_sessions`) expose composite keys `(factory_id, id)` referenced by child tables so cross-factory references are rejected by PostgreSQL foreign keys.
- **EF Core Global Query Filters & Write Guard**: `MheDbContext` automatically applies `!HasActiveFactoryScope || e.FactoryId == ScopedFactoryId` on factory-owned entities and rejects cross-factory `SaveChangesAsync` writes with `403 CROSS_FACTORY_WRITE_DENIED`.
- **Anti-Double-Allocation Indexes**: Partial unique indexes `IX_booking_assignments_booking_id` (`assignment_status = 'ACTIVE'`), `IX_mhe_assets_current_booking_id` (`current_booking_id IS NOT NULL`), `IX_driver_availability_current_booking_id` (`current_booking_id IS NOT NULL`), and deduplication index `IX_booking_driver_notifications_booking_id_dispatch_attempt_numb~`.

---

## 4. Trusted Provisioned Factory Context & Security

- `HmacContextTokenService` signs `TokenPayload` (`ProvisionedContextId`, `FactoryId`, `ContextType`, `DriverId`, `DeviceOrStationCode`, `ExpiresAtUtc`) with HMAC-SHA256 (`ContextAuth:SigningKey` via configuration/environment).
- `FactoryContextAuthorizationMiddleware` validates signature, expiration, and non-revoked DB state in `provisioned_contexts`.
- Client-supplied `X-Factory-Id` headers or `?factoryId=` query values differing from the verified token trigger `403 CROSS_FACTORY_ACCESS_DENIED` and write an `audit_logs` record.
- No secrets, passwords, or connection strings are hardcoded in `appsettings.json` or Angular source files.

---

## 5. CSV & JSON Data Import Pipeline

- `DataImportService` supports all 9 datasets (`Factories`, `FactoryLocations`, `FactoryRoadNodes`, `FactoryRoadEdges`, `MheTypes`, `MheAssets`, `Drivers`, `DriverFactoryAssignments`, `DriverQualifications`) in both CSV and JSON with `?dryRun=true|false`.
- Validates required fields, duplicate keys/asset numbers, coordinate bounds (`[-90..90]`, `[-180..180]`), factory geofences, positive capacities/distances/speeds, self-loop edges, operational vs. availability status consistency, foreign keys, and factory isolation.
- Commits inside PostgreSQL transactions and records audit history in `data_import_jobs` and `audit_logs`.
- Clearly labelled fictional templates are placed in `shared/sample-templates/EXAMPLE_DO_NOT_USE_*`.
