# Use Cases — Caterpillar Industrial MHE System

This document catalogs the core operational, security, edge-case, and failure-recovery use cases driving the system design.

---

## UC-01: Provisioned Factory Context Access (Zero Login Screen)
- **Primary Actors**: Factory Requestor (User Portal), Driver (Driver Portal), Factory Admin
- **Preconditions**: A factory exists in `Factories`; a `ProvisionedContexts` record has been created for the User Portal deployment or Driver Tablet.
- **Main Flow**:
  1. Portal loads its provisioned signed context token from deployment config / secure device storage (no login prompt).
  2. Every REST call includes the signed context credential; SignalR includes it on handshake.
  3. Backend `FactoryContextAuthorizationMiddleware` validates signature, revocation status, expiration, and factory membership.
  4. Backend attaches `ICurrentFactoryContext` containing `FactoryId`, `ContextType`, and (for drivers) `DriverId`.
- **Alternate / Security Rejection Flow**:
  - Request attempts to pass `?factoryId=<other-factory>` or `BookingId` belonging to another factory.
  - Backend rejects with `403 Forbidden` (or `404` where resource enumeration must be prevented) and logs a `CROSS_FACTORY_ACCESS_DENIED` entry in `AuditLogs`.

---

## UC-02: Immediate MHE Booking & 13-Second Dynamic Radius Dispatch
- **Primary Actors**: Factory Requestor, System Dispatch Worker, Eligible Drivers
- **Main Flow**:
  1. Requestor opens User Portal home screen; portal loads authorized factory map, searchable locations, and `MheTypes` inventory summary.
  2. Requestor picks Pickup location, Drop location, MHE category (e.g., `Forklift 3T`), and Booking Type = `IMMEDIATE`.
  3. Requestor clicks **Book MHE**.
  4. Backend validates locations belong to `FactoryId`, checks MHE type validity, creates `Bookings` (`SEARCHING_FOR_DRIVER`), `BookingLocations`, and `BookingStatusHistory`.
  5. At `T = 0s`, backend searches PostgreSQL for eligible drivers within `InitialRadiusMeters` (default `100m`) of pickup.
  6. Matching eligible drivers receive SignalR `NewBookingRequest` and are recorded in `BookingDriverNotifications`.
  7. User Portal transitions to the **Searching for Driver** view showing Booking ID, radius (`100m`), drivers notified, and countdown.
  8. Every **13 seconds** (`T = 13s, 26s, 39s...`), `DynamicDispatchWorker` increments radius by `100m`, queries **only** newly covered eligible drivers not yet in `BookingDriverNotifications`, notifies them via SignalR, and pushes progress updates to the User Portal.
- **Alternate Flows**:
  - **Max Radius Reached (`DRIVER_NOT_FOUND`)**: If radius reaches `MaxRadiusMeters` with no acceptance, status updates to `DRIVER_NOT_FOUND`, User Portal receives notification with **Retry** and **Cancel** buttons.
  - **User Cancels While Searching**: User cancels booking -> status becomes `CANCELLED`; dispatch stops immediately; notified drivers receive `BookingOfferClosed`.

---

## UC-03: Scheduled MHE Booking & Timed Release
- **Primary Actors**: Factory Requestor, Scheduled Release Worker
- **Preconditions**: Requestor selects `SCHEDULED`, future `ScheduledStartAt`, and estimated duration.
- **Main Flow**:
  1. Backend validates `ScheduledStartAt` is within the factory's allowed booking horizon and lead-time rules.
  2. Backend checks capacity: `(Total operational MHE assets of MheTypeId in factory - Overlapping active/scheduled bookings) >= 1` AND `(Qualified active drivers in factory - Overlapping scheduled assignments) >= 1`.
  3. Booking is persisted in `CREATED` (`IsScheduled = true`, `ScheduledReleaseAt = ScheduledStartAt - DispatchLeadTimeMinutes`).
  4. At `ScheduledReleaseAt`, `ScheduledBookingReleaseWorker` transitions booking to `SEARCHING_FOR_DRIVER` and triggers `T = 0s` dispatch + notifications.
- **Exception Flow**:
  - Slot capacity exhausted -> `409 Conflict` with clear conflict message; no overbooked slot created.

---

## UC-04: Concurrent Driver Acceptance (Race Condition Resolution)
- **Primary Actors**: Driver A, Driver B (both notified for same booking)
- **Main Flow**:
  1. Driver A and Driver B tap **Accept** within milliseconds of each other.
  2. Backend opens ACID transaction with `SELECT ... FOR UPDATE` on `Bookings` row.
  3. Driver A acquires the row lock first, verifies `Status == SEARCHING_FOR_DRIVER`, verifies Driver A availability, and locks one compatible available `MheAsset` (`FOR UPDATE SKIP LOCKED`, prioritizing Driver A's checked-out asset if compatible).
  4. Backend allocates `MheAsset` (`ALLOCATED`), assigns Driver A (`BookingAssignments`), sets `Bookings.Status = ACCEPTED`, cancels further radius expansion, and commits.
  5. Driver B acquires lock after commit (or times out/sees updated status), observes `Status != SEARCHING_FOR_DRIVER`, rolls back cleanly, receives `409 Conflict` (`BOOKING_ALREADY_ASSIGNED`), and UI removes the offer.
  6. User Portal receives SignalR `BookingAccepted` popup containing actual `MheAsset.AssetNumber`, Driver name/ID, MHE category, ETA, and driver coordinates.

---

## UC-05: A* Navigation to Pickup & Live User Tracking
- **Primary Actors**: Assigned Driver, Factory Requestor
- **Main Flow**:
  1. Upon acceptance, `AStarRoutingService` snaps Driver position and Pickup coordinates to `FactoryRoadNodes`/`FactoryRoadEdges`.
  2. A* calculates shortest valid path respecting one-way streets, closed edges, restricted zones, and MHE clearance/weight limits.
  3. Route is persisted in `Routes` (`LEG_TO_PICKUP`) and sent to Driver Portal and User Portal.
  4. Driver Portal emits GPS points via SignalR/REST; backend filters via Kalman filter, matches via HMM/Viterbi, updates Redis/PostgreSQL, recalculates road-based remaining distance & ETA, and broadcasts `DriverLocationUpdated` to the booking's User Portal group.
- **Exception Flow**:
  - Road closures isolate pickup from driver -> A* returns `NO_VALID_ROUTE`, alerts dispatcher/driver, and never invents a straight-line path.

---

## UC-06: Secure Pickup OTP Generation & Verification
- **Primary Actors**: Assigned Driver, Factory Requestor
- **Main Flow**:
  1. Driver arrives at pickup zone and taps **Arrived at Pickup**.
  2. Backend validates state (`ACCEPTED` or `EN_ROUTE_TO_PICKUP`), logs `ARRIVED_AT_PICKUP`, generates a CSPRNG 6-digit OTP, stores `HMAC-SHA256` hash + expiry + `MaxAttempts = 5` in `DeliveryOtps`, and transitions to `OTP_PENDING`.
  3. Backend pushes `OtpGeneratedForUser` with plaintext OTP **exclusively** to User Portal booking group. Driver APIs omit OTP completely.
  4. Requestor reads OTP verbally/visually to Driver; Driver enters OTP in Driver Portal and submits.
  5. Backend verifies rate limit, expiry, single-use status, and constant-time hash comparison.
  6. On success: marks `DeliveryOtps.ConsumedAt`, creates `DeliveryVerifications (PICKUP)`, transitions to `PICKUP_VERIFIED` -> `EN_ROUTE_TO_DESTINATION`, calculates A* route from Pickup to Drop, and notifies User Portal (`PickupVerified`).
- **Alternate Flows**:
  - **Wrong OTP**: Increments `FailedAttempts`, returns remaining attempts; locks after `MaxAttempts` and logs `AuditLogs`.
  - **Expired OTP**: Rejects (`OTP_EXPIRED`); allows authorized regeneration if booking remains in `OTP_PENDING`.

---

## UC-07: Delivery Completion & Configurable Employee Confirmation
- **Primary Actors**: Assigned Driver, Factory Requestor
- **Main Flow**:
  1. Driver navigates A* Pickup-to-Drop route to destination.
  2. Driver taps **Delivered**.
  3. Backend verifies current state (`EN_ROUTE_TO_DESTINATION` or `ARRIVED_AT_DESTINATION`) and asserts `PickupVerified == true`.
  4. **If `RequireEmployeeDeliveryConfirmation == false`**: Backend records delivery timestamp & GPS coordinates, creates `DeliveryVerifications (DELIVERY)`, transitions booking to `COMPLETED`, releases driver & MHE availability, and sends `DeliveryCompleted` to User Portal ("MHE DELIVERED SUCCESSFULLY" modal).
  5. **If `RequireEmployeeDeliveryConfirmation == true`**: Backend transitions to `ARRIVED_AT_DESTINATION`, prompts User Portal for **Confirm Delivery**, and completes upon requestor confirmation.

---

## UC-08: Automatic Delay Detection, Wrong-Route Detection & Issue Reporting
- **Primary Actors**: Tracking Pipeline, Requestor, Driver, Dispatcher
- **Main Flow**:
  1. Tracking pipeline smooths incoming GPS via Kalman filter and runs HMM/Viterbi map matching against factory road edges.
  2. If Viterbi-snapped position exceeds `DeviationThresholdMeters` from the active A* route for `N` consecutive readings (preventing noise false positives), backend logs `RouteDeviationEvents`, flags booking, and emits `RouteDeviationDetected` to User Portal & Dispatcher feed.
  3. If `UtcNow + RemainingEta > BaselineEta + DelayThresholdSeconds` or vehicle stalls unexpectedly, backend emits `DriverDelayed` to User Portal & Dispatcher.
  4. Requestor can report `DRIVER_LATE`, `WRONG_ROUTE`, `NOT_MOVING`, `OTHER`; Driver can report `ROAD_BLOCKED`, `DESTINATION_INACCESSIBLE`, `EQUIPMENT_ISSUE`, `SAFETY_ISSUE`, `OTHER_DELAY`. Reports persist in `DelayReports`. If driver reports `ROAD_BLOCKED`, road edge status can be flagged by dispatcher to trigger dynamic A* rerouting.

---

## UC-09: Offline Driver GPS Buffering & Idempotent Reconnection Sync
- **Primary Actors**: Driver Portal, Backend Tracking API
- **Main Flow**:
  1. Driver drives through a low-Wi-Fi steel bay; SignalR connection drops.
  2. Driver Portal switches connectivity indicator to **Offline (Buffering)** and stores GPS fixes locally with `ClientTimestampUtc` and unique `PointId` UUIDs.
  3. Critical actions (Accept, OTP Verify, Delivered) remain blocked/marked *Requires Server Confirmation*.
  4. Connectivity restores; SignalR auto-reconnects; Driver Portal flushes buffered GPS batch in chronological order with `Idempotency-Key`.
  5. Backend deduplicates via `PointId`/`IdempotencyRecords`, preserves chronological trajectory, updates latest position only if newer than current server timestamp, and clears stale indicator.

---

## UC-10: Factory, MHE & Road-Network CSV/JSON Import
- **Primary Actors**: Operations Admin / Seed Automation
- **Main Flow**:
  1. Admin uploads CSV/JSON dataset for Factory Locations, MheTypes, MheAssets, Drivers/Qualifications, or Road Nodes/Edges.
  2. Import service parses & runs referential, domain, and geometric validations in a staging pass.
  3. If validation errors exist (duplicate MHE asset number, invalid factory reference, non-positive capacity, invalid coordinates, dangling edge nodes, conflicting status), import rejects cleanly (or reports row-level errors in `DataImportJobs`) without corrupting PostgreSQL state.
  4. Valid dataset commits atomically inside a PostgreSQL transaction and invalidates cached factory road graph / MHE summaries.
