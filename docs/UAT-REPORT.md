# User Acceptance Test (UAT) & Workflow Validation Report

## 1. Execution Scope

- **Backend**: ASP.NET Core `.NET 10` (`MHE.API`) + `PostgreSQL 18.6` (`DynamicDispatchWorker` enabled, `MinBroadcastIntervalSeconds = 0` for UAT SignalR event assertions)
- **Dataset**: Synthetic UAT dataset (`shared/pilot-templates/PILOT_UAT_SYNTHETIC_*`) imported end-to-end via `/api/v1/admin/import/*` CSV multipart uploads
- **Frontend**: `user-portal` (6/6 Karma), `driver-portal` (10/10 Karma), `admin-portal` (3/3 Karma)

---

## 2. UAT Scenario Matrix

### 2.1 Employee (`USER_PORTAL`)
| ID | Scenario | Expected Result | Observed Result & Evidence | Status |
| :---: | :--- | :--- | :--- | :---: |
| UAT-E1 | Load factory locations & MHE types | Strict factory-scoped locations & aggregate MHE counts without asset leaks | Verified in `PilotDatasetImport_Full29StepEndToEnd_UatWorkflow_And_FeedbackLifecycle` | **PASS** |
| UAT-E2 | Create immediate booking & watch 13s search | Booking created (`SEARCHING_FOR_DRIVER`), worker expands radius & matches eligible driver | Verified live `DynamicDispatchWorker` radius expansion (`100 m -> 200 m`) | **PASS** |
| UAT-E3 | Track driver & ETA live on SignalR | `DriverLocationUpdated` pushed with Kalman + HMM confidence (`mapMatchConfidence != null`) | Verified via `/hubs/booking` & `/api/v1/tracking/bookings/{id}/latest` | **PASS** |
| UAT-E4 | Receive secure Pickup OTP | 6-digit OTP pushed strictly to `/hubs/booking` (`OtpGeneratedForUser`); absent from DB/driver | Verified length `6` on `userHub`; Phase 6 checks zero plaintext leakage | **PASS** |
| UAT-E5 | Delivery completion & booking history | `DeliveryCompleted` SignalR push received; booking ledger shows completed trip | Verified via `userHub` + `BookingHistoryComponent` Karma specs | **PASS** |
| UAT-E6 | Cancel pre-pickup & submit Pilot Feedback | Cancellation frees resources; `POST /api/v1/feedback` persists item & raises alert if `CRITICAL` | Verified cancellation (Phase 4) & Pilot Feedback (Phase 9) | **PASS** |

### 2.2 Driver (`DRIVER_PORTAL`)
| ID | Scenario | Expected Result | Observed Result & Evidence | Status |
| :---: | :--- | :--- | :--- | :---: |
| UAT-D1 | Duty availability & receive request | Driver online at `PN_DOCK_A` receives `NewBookingRequest` on `DriverHub` | Verified offer delivery at `200 m` radius | **PASS** |
| UAT-D2 | Atomic job acceptance & MHE allocation | Locking booking/driver/asset allocates 1 MHE unit & computes `LEG_TO_PICKUP` A* route | Verified `ACCEPTED` + active `RouteToPickup` | **PASS** |
| UAT-D3 | Start nav & stream GPS telemetry | Chronological GPS processed through Kalman + HMM; `MAP_MATCH_CONFIDENCE` stored | Verified 4 waypoint pings & `TrackingSnapshot` | **PASS** |
| UAT-D4 | Pickup arrival geofence & OTP verification | `arrive-pickup` succeeds inside geofence; valid OTP unlocks `LEG_TO_DESTINATION` (`371.3 m`) | Verified `EN_ROUTE_TO_DESTINATION` & route distance `371.3 m` | **PASS** |
| UAT-D5 | Destination arrival & delivery completion | `arrive-destination` + `deliver` transitions booking to `COMPLETED` & audits `BOOKING_DELIVERY_COMPLETED` | Verified HTTP 200 & PostgreSQL audit trail | **PASS** |
| UAT-D6 | Offline GPS IndexedDB buffering & sync | Telemetry queues offline in IndexedDB and batch-syncs idempotently on reconnect | Verified in `OfflineGpsQueueService` Karma + Phase 4 batch sync test | **PASS** |

### 2.3 Administrator & Operations (`ADMIN_PORTAL`)
| ID | Scenario | Expected Result | Observed Result & Evidence | Status |
| :---: | :--- | :--- | :--- | :---: |
| UAT-A1 | Provision Pilot factory (`IsPilot=true`) & import CSV | Pilot factory created; all 8 CSV datasets commit with `0` rejected rows | Verified via `/api/v1/admin/factories` + CSV importer | **PASS** |
| UAT-A2 | Run formal Dataset Readiness Validation | Clean graph returns `IsReadyForOperations = true`, `ErrorsCount = 0`; defects flagged cleanly | Verified in API integration test & `Phase9GpsAndRoutingValidationTests` | **PASS** |
| UAT-A3 | Live Dashboard & Audit Logs | Dashboard counts `CompletedBookings24h = 1`; audit contains `BOOKING_DELIVERY_COMPLETED` | Verified via `opClient` & `audClient` + `app.spec.ts` | **PASS** |
| UAT-A4 | RBAC boundary & Pilot Feedback Triage | `READ_ONLY_AUDITOR` receives `403`; `DISPATCH_OPERATOR` resolves feedback (`RESOLVED`) | Verified `403 Forbidden` & `200 OK RESOLVED` | **PASS** |
