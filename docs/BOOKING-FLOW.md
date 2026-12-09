# Booking State Machine & End-to-End Operational Flows

## 1. Booking State Machine Diagram

```mermaid
stateDiagram-v2
    [*] --> CREATED : Immediate or Scheduled Booking Validated

    CREATED --> SEARCHING_FOR_DRIVER : Immediate Start (T=0s) / Scheduled Release Time Reached
    CREATED --> CANCELLED : Requestor Cancels Before Release
    CREATED --> EXPIRED : Scheduled Window Missed Before Dispatch

    SEARCHING_FOR_DRIVER --> ACCEPTED : Atomic Driver + MHE Allocation
    SEARCHING_FOR_DRIVER --> DRIVER_NOT_FOUND : Max Radius Reached Without Acceptance
    SEARCHING_FOR_DRIVER --> CANCELLED : Requestor / Dispatcher Cancels
    SEARCHING_FOR_DRIVER --> EXPIRED : Dispatch TTL Exceeded

    DRIVER_NOT_FOUND --> SEARCHING_FOR_DRIVER : Requestor Triggers Retry
    DRIVER_NOT_FOUND --> CANCELLED : Requestor Cancels After Not Found

    ACCEPTED --> EN_ROUTE_TO_PICKUP : Driver Starts Pickup Navigation / Moves
    ACCEPTED --> ARRIVED_AT_PICKUP : Driver Already Within Pickup Geofence
    ACCEPTED --> CANCELLED : Pre-Pickup Cancellation
    ACCEPTED --> FAILED : Equipment / Safety Breakdown

    EN_ROUTE_TO_PICKUP --> ARRIVED_AT_PICKUP : Driver Marks Arrived at Pickup
    EN_ROUTE_TO_PICKUP --> CANCELLED : Pre-Pickup Cancellation
    EN_ROUTE_TO_PICKUP --> FAILED : Breakdown / Route Blocked

    ARRIVED_AT_PICKUP --> OTP_PENDING : Backend Generates Hashed Pickup OTP
    ARRIVED_AT_PICKUP --> CANCELLED : Pre-Pickup Cancellation

    OTP_PENDING --> PICKUP_VERIFIED : Driver Submits Valid Single-Use OTP
    OTP_PENDING --> CANCELLED : Cancelled Before Pickup Verified
    OTP_PENDING --> FAILED : OTP Locked / Critical Incident

    PICKUP_VERIFIED --> EN_ROUTE_TO_DESTINATION : Pickup->Drop A* Route Activated

    EN_ROUTE_TO_DESTINATION --> ARRIVED_AT_DESTINATION : Driver Arrives at Destination
    EN_ROUTE_TO_DESTINATION --> COMPLETED : Driver Marks Delivered (Auto-Confirm Factories)
    EN_ROUTE_TO_DESTINATION --> FAILED : Critical Breakdown / Incident

    ARRIVED_AT_DESTINATION --> COMPLETED : Delivered Confirmed (Driver or Employee Confirmation)
    ARRIVED_AT_DESTINATION --> FAILED : Critical Breakdown / Incident

    COMPLETED --> [*]
    CANCELLED --> [*]
    EXPIRED --> [*]
    FAILED --> [*]
```

---

## 2. Explicit State Transition Rules & Guards

Any transition not listed below is **rejected by `BookingStateMachine` with `409 Conflict` (`INVALID_STATE_TRANSITION`)**.

| From | To | Allowed Actor | Mandatory Preconditions / Guards | Side Effects |
| :--- | :--- | :--- | :--- | :--- |
| `(none)` | `CREATED` | User Portal | Valid factory context, valid pickup/drop in factory, active MHE type, capacity OK (if scheduled) | Persist booking + locations + `BookingStatusHistory` |
| `CREATED` | `SEARCHING_FOR_DRIVER` | System | Immediate booking OR `UtcNow >= ScheduledReleaseAt` | Initialize radius `100m`, set `NextRadiusExpansionAt = T0 + 13s`, trigger `T=0s` search |
| `CREATED` | `CANCELLED` | User / Dispatcher | Before release | Record reason in history |
| `CREATED` | `EXPIRED` | System | `UtcNow > ScheduledStartAt + GraceWindow` | Notify User Portal |
| `SEARCHING_FOR_DRIVER` | `ACCEPTED` | Driver Portal | Atomic `FOR UPDATE` locks on booking + driver + compatible MHE asset; driver qualified & eligible | Lock MHE (`ALLOCATED`), lock driver (`ON_TRIP`), compute Driver->Pickup A* route, emit `BookingAccepted` + `BookingOfferClosed` |
| `SEARCHING_FOR_DRIVER` | `DRIVER_NOT_FOUND` | System | `NextRadius > MaxRadiusMeters` with zero acceptance | Emit `NoDriverFound` to User Portal |
| `SEARCHING_FOR_DRIVER` | `CANCELLED` | User / Dispatcher | Not yet accepted | Stop dispatch, emit `BookingOfferClosed` |
| `DRIVER_NOT_FOUND` | `SEARCHING_FOR_DRIVER` | User Portal | User clicks Retry | Increment `DispatchAttemptNumber`, reset radius to `InitialRadiusMeters` |
| `ACCEPTED` | `EN_ROUTE_TO_PICKUP` | Driver / System | Active assignment exists; valid Driver->Pickup route | Open/activate `TrackingSession`, emit `BookingStatusChanged` |
| `ACCEPTED` / `EN_ROUTE_TO_PICKUP` | `ARRIVED_AT_PICKUP` | Driver Portal | Driver owns active assignment | Log arrival timestamp, immediately trigger OTP creation -> `OTP_PENDING` |
| `ARRIVED_AT_PICKUP` | `OTP_PENDING` | System | Immediate sub-transition after arrival | Generate CSPRNG OTP, store salted HMAC hash, emit `OtpGeneratedForUser` to User ONLY |
| `OTP_PENDING` | `PICKUP_VERIFIED` | Driver Portal | Unconsumed, unexpired, unlocked OTP matches hash; within rate limit | Mark OTP consumed, record `DeliveryVerifications(PICKUP)`, compute Pickup->Drop A* route, emit `PickupVerified` |
| `PICKUP_VERIFIED` | `EN_ROUTE_TO_DESTINATION` | System / Driver | Pickup->Drop A* route generated | Transition tracking leg to `LEG_TO_DESTINATION` |
| `EN_ROUTE_TO_DESTINATION` | `ARRIVED_AT_DESTINATION` | Driver Portal | `PickupVerifiedAt != null` | Record destination arrival timestamp |
| `EN_ROUTE_TO_DESTINATION` / `ARRIVED_AT_DESTINATION` | `COMPLETED` | Driver (if auto-confirm) OR User (if confirmation required) | `PickupVerifiedAt != null`; valid delivery timestamp/location | Create `DeliveryVerifications(DELIVERY)`, release MHE & Driver availability, close `TrackingSession`, emit `DeliveryCompleted` |
| `ACCEPTED`..`OTP_PENDING` | `CANCELLED` | User / Dispatcher | Before `PICKUP_VERIFIED` | Release allocated MHE & driver back to `AVAILABLE` |
| Active non-terminal | `FAILED` | Driver / Dispatcher | Safety/equipment breakdown reported | Release/mark MHE `MAINTENANCE` if equipment issue, notify User & Dispatcher |

---

## 3. Sequence Diagrams

### 3.1 Immediate Booking, 13-Second Radius Expansion & Atomic Acceptance

```mermaid
sequenceDiagram
    autonumber
    actor Req as Factory Requestor (User Portal)
    participant API as MHE.API & BookingService
    participant DB as PostgreSQL (PostGIS)
    participant Worker as DynamicDispatchWorker
    participant Hub as SignalR (DriverHub / BookingHub)
    actor D1 as Driver 1 (150m away)
    actor D2 as Driver 2 (180m away)

    Req->>API: POST /api/v1/bookings (Immediate, Pickup, Drop, MheType)
    API->>DB: Validate FactoryId, Locations, MheType & Create Booking (SEARCHING_FOR_DRIVER, R=100m)
    API-->>Req: 201 Created (BookingId, Status=SEARCHING_FOR_DRIVER)

    Note over Worker,DB: T = 0s (Immediate Sweep, R = 100m)
    Worker->>DB: Query eligible drivers <= 100m (none found)
    Worker->>Hub: DispatchProgressUpdated(radius=100m, notified=0)
    Hub-->>Req: Live Progress (100m)

    Note over Worker,DB: T = 13s (First 13-Second Expansion, R = 200m)
    Worker->>DB: UPDATE radius=200m, next_expansion=+13s; Query eligible drivers <= 200m NOT IN notified
    DB-->>Worker: Matches [Driver 1 (150m), Driver 2 (180m)]
    Worker->>DB: INSERT BookingDriverNotifications (Driver 1, Driver 2)
    Worker->>Hub: NewBookingRequest -> driver:D1, driver:D2
    Hub-->>D1: Display Booking Offer (150m)
    Hub-->>D2: Display Booking Offer (180m)

    par Concurrent Acceptance Race
        D1->>API: POST /api/v1/driver/bookings/{id}/accept
        D2->>API: POST /api/v1/driver/bookings/{id}/accept
    end

    API->>DB: BEGIN TX -> SELECT Booking FOR UPDATE (D1 wins lock)
    API->>DB: Lock D1 DriverAvailability + Lock Compatible MheAsset (FOR UPDATE SKIP LOCKED)
    API->>DB: Set Status=ACCEPTED, MHE=ALLOCATED, Assignment=ACTIVE -> COMMIT
    API-->>D1: 200 OK (BookingAccepted + Allocated MheAssetNumber + Pickup A* Route)

    Note over API,DB: D2 acquires lock after D1 commits -> Status != SEARCHING_FOR_DRIVER
    API-->>D2: 409 Conflict (BOOKING_ALREADY_ASSIGNED)

    API->>Hub: BookingAccepted -> booking:{id} (User) & BookingOfferClosed -> driver:D2
    Hub-->>Req: Popup: Driver 1 Assigned + MHE Asset # + ETA + Navigate to Live Map
    Hub-->>D2: Remove Offer Card
```

---

### 3.2 Pickup OTP Verification, A* Leg Recalculation & Delivery Completion

```mermaid
sequenceDiagram
    autonumber
    actor Drv as Assigned Driver (Driver Portal)
    participant API as MHE.API (OTP & Routing)
    participant DB as PostgreSQL
    participant Hub as SignalR Hubs
    actor Req as Factory Requestor (User Portal)

    Drv->>API: POST /api/v1/driver/bookings/{id}/arrive-pickup
    API->>DB: Validate state (EN_ROUTE_TO_PICKUP) -> Log ARRIVED_AT_PICKUP
    API->>API: Generate CSPRNG 6-digit OTP + HMAC-SHA256 Hash + Salt (TTL 5m)
    API->>DB: Insert DeliveryOtps (hash only) + Transition to OTP_PENDING
    API-->>Drv: 200 OK (Status=OTP_PENDING; NO OTP IN RESPONSE)
    API->>Hub: OtpGeneratedForUser(otpPlaintext) -> booking:{id} ONLY
    Hub-->>Req: Display Pickup OTP Card (e.g., 482910)

    Req-->>Drv: Verbally/visually shares OTP 482910 at dock
    Drv->>API: POST /api/v1/driver/bookings/{id}/verify-otp { otp: "482910" }
    API->>DB: Check Rate Limit, Expiry, Attempts, Constant-Time HMAC Match
    API->>DB: Mark OTP Consumed, Insert DeliveryVerifications(PICKUP)
    API->>API: Run A* Pathfinding (Pickup -> Drop) on Factory Road Graph
    API->>DB: Persist Route (LEG_TO_DESTINATION), Status=PICKUP_VERIFIED -> EN_ROUTE_TO_DESTINATION
    API-->>Drv: 200 OK (PickupVerified + Drop A* Route + ETA)
    API->>Hub: PickupVerified + RouteUpdated -> booking:{id}
    Hub-->>Req: Hide OTP, Show En Route to Destination Live Map

    Drv->>API: POST /api/v1/driver/bookings/{id}/deliver { lat, lon }
    API->>DB: Verify state & PickupVerifiedAt != null
    alt RequireEmployeeDeliveryConfirmation == false
        API->>DB: Record DeliveryVerifications(DELIVERY), Status=COMPLETED, Release Driver & MHE
        API->>Hub: DeliveryCompleted -> booking:{id}
        Hub-->>Req: Popup "MHE DELIVERED SUCCESSFULLY" (Asset #, Driver, Duration)
    else RequireEmployeeDeliveryConfirmation == true
        API->>DB: Status=ARRIVED_AT_DESTINATION
        API->>Hub: BookingStatusChanged(ARRIVED_AT_DESTINATION) -> booking:{id}
        Req->>API: POST /api/v1/bookings/{id}/confirm-delivery
        API->>DB: Status=COMPLETED, Release Driver & MHE
        API->>Hub: DeliveryCompleted -> booking:{id}
    end
```

---

### 3.3 Offline GPS Buffering, Reconnection Sync & Deviation Detection

```mermaid
sequenceDiagram
    autonumber
    actor Drv as Driver Portal (IndexedDB Queue)
    participant Net as SignalR / REST
    participant Trk as Tracking Pipeline (Kalman + HMM/Viterbi)
    participant Redis as Redis Hot State
    participant DB as PostgreSQL
    actor Req as User Portal

    Note over Drv,Net: Wi-Fi drops inside steel bay
    Drv->>Drv: SignalR Closed -> UI Badge "Offline (Buffering GPS)"
    Drv->>Drv: Save GPS fixes locally (PointId UUID, ClientTimestampUtc)

    Note over Drv,Net: Connectivity Restores
    Drv->>Net: SignalR Reconnect + POST /api/v1/tracking/locations/batch (Idempotency-Key, sorted points)
    Net->>Trk: Process chronological point batch (dedup via PointId)
    loop Each New Point
        Trk->>Trk: KalmanFilter2D -> Denoised (lat, lon)
        Trk->>Trk: HmmViterbiMatcher -> Matched Road Edge
        Trk->>Trk: Evaluate Distance to Assigned A* Route (Hysteresis check)
    end
    Trk->>DB: Bulk Insert DriverLocations + RouteDeviationEvents (if triggered)
    Trk->>Redis: Update Latest Driver Telemetry + Kalman Covariance
    Trk->>Net: DriverLocationUpdated (+ RouteDeviationDetected if persistent off-route)
    Net-->>Req: Smooth Live Map Catch-up + Stale/Live Indicator
```

---

## 4. Operational Alert Escalation Hooks (Phase 8)

Throughout the booking lifecycle, operational anomalies automatically upsert deduplicated rows into `operational_alerts` (scoped by `(factory_id, deduplication_key)`) and broadcast `OperationalAlertRaised` / `OperationalAlertUpdated` to authorized `factory-dispatchers:{factoryId}` Admin Portal connections:

| Lifecycle Trigger | Alert Type | Severity | Deduplication Key Pattern |
| :--- | :--- | :--- | :--- |
| Max dispatch radius reached (`DRIVER_NOT_FOUND`) | `NO_DRIVER_FOUND` | `Warning` | `NODRV:{bookingId}` |
| Confirmed 3+ point route deviation | `ROUTE_DEVIATION` | `Warning` | `DEV:{bookingId}:{driverId}` |
| HMM map-match confidence below threshold (`< 0.35`) | `LOW_MATCH_CONFIDENCE` | `Info` | `LOWCONF:{driverId}` |
| Pickup OTP brute-force lockout triggered | `OTP_LOCKOUT` | `Critical` | `OTPLOCK:{bookingId}` |
| Requestor or driver incident/delay report | `ROAD_BLOCKED` or `TRIP_DELAY` | `Warning` / `Critical` (`SAFETY_ISSUE`) | `REPORT:{bookingId}:{category}` |
