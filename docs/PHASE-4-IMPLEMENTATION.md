# Phase 4 Implementation Summary — Booking Workflow & Dynamic Dispatch Engine

## 1. Overview

Phase 4 implements the end-to-end industrial booking lifecycle, slot capacity validation for scheduled bookings, periodic **13-second expanding-radius dispatch broadcasting**, PostgreSQL geospatial candidate filtering, driver offer deduplication, **atomic PostgreSQL row-locked booking acceptance** with automatic single-MHE allocation, SignalR live notifications, retry/cancellation handling, and explicit Phase 5/6 routing & handover boundaries.

---

## 2. Implemented Capabilities

### 2.1 Booking Creation & Validation (`BookingService`)
- Enforces `ICurrentFactoryContext` (verified factory ID from signed context token; never trusts client-supplied `factoryId`).
- Supports `Idempotency-Key` header replay/conflict detection via `idempotency_records`.
- Validates MHE category ownership/active status and optional capacity limits (`RequiredCapacityKg <= MaxCapacityKg`).
- Validates pickup and drop points against the factory geofence (`GeoMath.HaversineMeters`), referenced `factory_locations`, and prevents duplicate pickup/drop endpoints.
- **Immediate Bookings**: Created in `CREATED`, immediately transitioned via `BookingStateMachine` to `SEARCHING_FOR_DRIVER`, enqueued on `IDispatchWakeupSignal` so `DynamicDispatchWorker` runs the `T = 0s` sweep (`InitialRadius = 100m`) immediately without waiting for the next timer tick.
- **Scheduled Bookings**: Validated for future timestamp and overlapping capacity conflicts across `[ScheduledStartAt, ScheduledStartAt + EstimatedDurationMinutes)` against operational `MheAssets` vs. active qualified `Drivers` (`min(assetsCount, driversCount)`). Held in `CREATED` with `ScheduledReleaseAt = ScheduledStartAt - ScheduledReleaseLeadMinutes` until released by the background worker.

### 2.2 Server-Authoritative 13-Second Dynamic Dispatch (`DynamicDispatchWorker` + `DynamicDispatchEngine`)
- `DynamicDispatchWorker` (`BackgroundService`) runs:
  - an immediate `Channel<Guid>` consumer (`ProcessImmediateSweepAsync`), and
  - a 1-second `PeriodicTimer` releasing due scheduled bookings (`ProcessScheduledReleasesAsync`) and advancing due searching bookings (`ProcessDueExpansionsAsync`).
- Uses PostgreSQL `FOR UPDATE SKIP LOCKED` in `DispatchRepository.ClaimBookingsDueForSweepOrExpansionAsync` so overlapping ticks or future horizontally scaled workers cannot double-dispatch the same booking.
- Expands `CurrentSearchRadiusMeters` by `RadiusIncrementMeters` (+100m default) every `ExpansionIntervalSeconds` (13s default) up to `MaxRadiusMeters`.
- When `targetRadius > MaxRadiusMeters` without an acceptance, atomically transitions `SEARCHING_FOR_DRIVER -> DRIVER_NOT_FOUND`, emits SignalR `NoDriverFound` and `BookingStatusChanged`, and records an audit entry.

### 2.3 PostgreSQL Geospatial Filtering & Driver Eligibility (`DispatchRepository.FindEligibleDriversAsync`)
Excludes any driver who fails any of the 7 conditions:
1. Active factory assignment in the booking's `FactoryId`.
2. Availability `Status = AVAILABLE`, `IsOnline = true`, and fresh heartbeat within `DriverHeartbeatTtlSeconds`.
3. Valid (`IsActive = true`, `ValidFrom <= utcNow`, unexpired) `DriverQualification` for the booking's `MheTypeId`.
4. Valid latest GPS coordinates inside the active search radius (`ST_DWithin` when PostGIS is installed via `PostGisCapabilityProbe`; indexed bounding-box + SQL Haversine fallback when running on PostgreSQL without PostGIS).
5. Compatible operational & available MHE asset (`MheAssets`) either already checked out by that driver (`CurrentDriverId = driver_id`) or unassigned (`CurrentDriverId IS NULL`) in the same factory matching `MheTypeId` and optional `RequiredCapacityKg`.
6. No conflicting active assignment on another booking.
7. Not already notified or rejected in the current `DispatchAttemptNumber` (deduplicated via `booking_driver_notifications` unique index `(booking_id, dispatch_attempt_number, driver_id)` when `ReNotifyAfterRejection = false`).

### 2.4 Atomic Driver Acceptance & Resource Allocation (`AtomicBookingAcceptanceRepository.TryAcceptBookingAsync`)
Inside a `RepeatableRead` PostgreSQL transaction:
1. Locks the target `bookings` row (`FOR UPDATE`) and verifies `Status == SEARCHING_FOR_DRIVER`.
2. Locks the driver's `driver_availability` row (`FOR UPDATE`), verifying active factory eligibility, active qualification, `AVAILABLE` + `IsOnline`, and no active booking conflict.
3. Selects and locks **one** operational, available compatible `MheAsset` (`ORDER BY (current_driver_id = driverId) DESC ... FOR UPDATE SKIP LOCKED`) so concurrent requests cannot allocate the same unit.
4. Atomically transitions `SEARCHING_FOR_DRIVER -> DRIVER_ASSIGNED` with optimistic concurrency token (`RowVersion`), creates the active `BookingAssignment` row (guarded by partial unique index `IX_booking_assignments_booking_id`), assigns `MheAsset.AvailabilityStatus = ALLOCATED`, `DriverAvailability.Status = ON_TRIP`, records `BookingStatusHistory`, closes remaining pending `BookingDriverNotifications` as `ACCEPTED_BY_OTHER`, and commits.
5. Emits real-time SignalR broadcasts:
   - `BookingAccepted` + `BookingStatusChanged` to the User booking group, and
   - `BookingOfferClosed` to every other notified driver who lost the race.

### 2.5 Cancellation, Retry & Phase 5/6 Integration Boundaries
- **Cancellation (`CancelBookingAsync`)**: Pre-pickup cancellation atomically releases any `ALLOCATED` `MheAsset` and `ON_TRIP` `DriverAvailability`, closes pending driver notifications, emits SignalR `BookingOfferClosed` and `BookingStatusChanged`, and writes history/audit logs.
- **Retry Search (`RetryBookingAsync`)**: Only permitted from `DRIVER_NOT_FOUND` or `EXPIRED`; increments `DispatchAttemptNumber`, resets `CurrentSearchRadiusMeters = InitialRadiusMeters`, clears pending/stale radius window, and re-enqueues onto `DynamicDispatchWorker`.
- **Phase 5 & 6 Boundaries**:
  - `RoutingFoundationService` queries road edges if loaded and explicitly returns `IsAvailable = false`, `UnavailableReason = "NO_VALID_ROUTE"` when the factory road graph is absent (full A* shortest-path computation is deferred to Phase 5).
  - Plaintext Pickup OTPs and Drop Completion workflows are not exposed to Driver Portal (`BookingMapper.ToDriverSafeDto` strips `PickupOtpForUserOnly`); server-side OTP verification executes in Phase 6.

---

## 3. Verified Phase 4 Tests

Verified cleanly via `dotnet test backend/MHE.sln --no-build --verbosity normal` against ephemeral local PostgreSQL 18.6:
- **`MHE.UnitTests` (15/15 passed)**: State transitions, HMAC context token integrity, geospatial Haversine bounds, explicit `NO_VALID_ROUTE`, 13s dynamic radius expansion + `DRIVER_NOT_FOUND`, and CSV/JSON import validation.
- **`MHE.IntegrationTests` (7/7 passed)**:
  1. End-to-end radius expansion (`100m -> 200m`), cross-factory isolation, SignalR offer delivery, concurrent `Task.WhenAll` acceptance race (1 `200 OK` vs 1 `409 Conflict`, single `BookingAssignment`, single `ALLOCATED` MHE asset), `BookingOfferClosed` broadcast, and cancel resource release.
  2. Scheduled booking slot conflict detection (`409 SCHEDULE_CONFLICT`) and background scheduled release transition (`CREATED -> SEARCHING_FOR_DRIVER`).
  3. Live `DynamicDispatchWorker` `BackgroundService` test: idempotent booking replay, immediate sweep, rejection suppression inside attempt #1, automatic exhaustion to `DRIVER_NOT_FOUND`, `RetryBooking` attempt #2, and subsequent acceptance.
  4. Offline GPS batch sync deduplication (`clientPointId`) and chronological timestamp resolution (`DriverAvailability` retains newest timestamp regardless of submission order).
