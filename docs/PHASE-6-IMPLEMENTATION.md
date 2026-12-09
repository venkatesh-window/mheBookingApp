# Phase 6 Implementation — Pickup OTP, Delivery Verification & Booking Completion

## Summary

Phase 6 implements the end-to-end physical handoff workflow connecting Phase 5 A* routing and live GPS tracking to secure booking execution:

1. **Pre-Pickup & Pickup Arrival Geofencing**
2. **CSPRNG Salted HMAC-SHA256 Pickup OTP Lifecycle**
3. **Resend Cooldown, Attempt Limits, Brute-Force Lockout, Expiry & Concurrency Protection**
4. **Automatic Activation of `LEG_TO_DESTINATION` A* Route upon Verification**
5. **Dual-Mode Delivery Completion (`RequireEmployeeDeliveryConfirmation` true/false)**
6. **User Portal & Driver Portal Real-Time UI + Karma & PostgreSQL Integration Verification**

---

## 1. Database & Domain Changes

Migration: `backend/src/MHE.Infrastructure/Persistence/Migrations/20261208045749_Phase6PickupOtpAndDeliveryVerification.cs`

- **`factory_dispatch_configs`** (`FactoryDispatchConfig`):
  - `otp_resend_cooldown_seconds` (`int`, default `30`, check `BETWEEN 5 AND 600`)
  - `otp_lockout_seconds` (`int`, default `300`, check `BETWEEN 30 AND 3600`)
  - `pickup_geofence_radius_meters` (`double precision`, default `35.0`)
  - `delivery_geofence_radius_meters` (`double precision`, default `35.0`)
  - `arrival_max_gps_accuracy_meters` (`double precision`, default `30.0`)
  - `arrival_max_gps_age_seconds` (`double precision`, default `30.0`)
- **`bookings`** (`Booking`):
  - `arrived_at_pickup_at`, `arrived_at_destination_at`, `driver_delivery_submitted_at`, `delivery_confirmed_at`
- **`delivery_otps`** (`DeliveryOtp`):
  - `driver_id`, `generation_sequence`, `cooldown_until`, `superseded_at`, `locked_until`, filtered active index on `(booking_id) WHERE consumed_at IS NULL AND superseded_at IS NULL`

---

## 2. Backend Security & Lifecycle Implementation

- **Crypto & Vault (`MHE.Application/Modules/Verification/OtpCryptoService.cs`, `MHE.Infrastructure/Security/OtpDisplayVault.cs`)**:
  - 6-digit OTPs generated with `RandomNumberGenerator.GetInt32(0, 1_000_000)`.
  - Each OTP record uses a unique 16-byte random salt (`otp_salt`) and keyed `HMAC-SHA256` over `{bookingId:N}:{salt}:{otpCode}` (`OtpSecurityOptions.Pepper`, bound from `Otp:Pepper` or derived from `ContextAuth:SigningKey`). Verification uses constant-time `CryptographicOperations.FixedTimeEquals`.
  - **Zero plaintext storage guarantee**: `delivery_otps`, `audit_logs`, Serilog outputs, and `notifications.payload_json` never store plaintext OTP codes (`PickupOtpGenerated` persists `otpCode: "[REDACTED]"`).
  - `OtpDisplayVault` stores short-lived `AesGcm`-sealed OTP payloads in `IMemoryCache` accessible exclusively to the authorized booking creator `ProvisionedContextId` (or `FactoryAdmin`) until expiry, consumption, supersession, or lockout.
- **Service & Atomic Transactions (`PickupAndDeliveryService.cs`, `VerificationRepository.cs`)**:
  - `POST /api/v1/driver/bookings/{bookingId}/start-pickup-route` -> `ACCEPTED -> EN_ROUTE_TO_PICKUP`.
  - `POST /api/v1/driver/bookings/{bookingId}/arrive-pickup` -> Validates driver ownership, MHE match, GPS validity/freshness/accuracy, and pickup Haversine geofence; supersedes prior OTPs; creates hashed `DeliveryOtp`; transitions to `OTP_PENDING`; emits `PickupOtpGenerated` strictly to `BookingHub` group `booking:{bookingId}` and `PickupVerificationStatusChanged` (redacted) to both portals.
  - `GET /api/v1/bookings/{bookingId}/pickup-otp` & `POST /api/v1/bookings/{bookingId}/resend-otp` (rate-limited `"otp-resend"`, enforces `OtpResendCooldownSeconds`, invalidates previous OTP, rejects `DriverPortal` contexts with `403`).
  - `POST /api/v1/driver/bookings/{bookingId}/verify-otp` (rate-limited `"otp-verify"`): Locks `bookings` and active `delivery_otps` rows with `SELECT ... FOR UPDATE`; validates single-use, lockout (`423`), expiry (`410`), attempt counting, constant-time HMAC check; records `DeliveryVerification(Pickup)`; advances `OTP_PENDING -> PICKUP_VERIFIED -> EN_ROUTE_TO_DESTINATION`; immediately triggers A* `LEG_TO_DESTINATION` calculation (`RouteRepository` supersedes prior active `LEG_TO_PICKUP` route) and broadcasts `PickupVerified` + `DestinationRouteAvailable`.
  - `POST /api/v1/driver/bookings/{bookingId}/arrive-destination` -> Validates `PickupVerifiedAt != null`, destination geofence, GPS freshness/accuracy, and transitions to `ARRIVED_AT_DESTINATION`.
  - `POST /api/v1/driver/bookings/{bookingId}/deliver` -> Prevents duplicate completion (`409`); either auto-completes (`COMPLETED`, writes `DeliveryVerification(Delivery)`, closes `BookingAssignment` & `TrackingSession`, frees `MheAsset` & `DriverAvailability`) or holds in `ARRIVED_AT_DESTINATION` emitting `DeliveryCompletionPending` until `POST /api/v1/bookings/{bookingId}/confirm-delivery` is invoked by the authorized User Portal / Admin.

---

## 3. Portal UI Updates

- **User Portal (`user-portal/src/app/features/live-tracking/live-tracking.component.ts`)**:
  - Pickup OTP card with live expiry countdown, Resend OTP action + cooldown timer, attempts counter / lock status, SignalR subscription to `PickupOtpGenerated` / `OtpGeneratedForUser` / `PickupVerificationStatusChanged` / `DestinationRouteAvailable` / `DeliveryCompletionPending`, and conditional employee **Confirm Delivery Received** workflow.
- **Driver Portal (`driver-portal/src/app/features/active-trip/active-trip.component.ts`)**:
  - Execution controls (`Start Route to Pickup`, `Arrived at Pickup`, touch-friendly 6-digit OTP keypad + countdown + lockout/attempts indicator, automatic map switch to `LEG_TO_DESTINATION` on OTP verification, `Arrived at Drop Location`, `Complete Delivery`), with offline guards disabling verification and completion when disconnected.

---

## 4. Verification Results

Executed immediately after Phase 6 completion:

- **Backend (`dotnet test MHE.sln`)**:
  - `MHE.UnitTests`: **38 / 38 passed** (including `OtpCryptoAndSecurityTests`).
  - `MHE.IntegrationTests` (against ephemeral PostgreSQL 18.6): **12 / 12 passed** (including `Phase6PickupOtpAndDeliveryIntegrationTests` covering SignalR OTP isolation, salted HMAC / zero plaintext audit-notification-DB checks, geofence/GPS accuracy/freshness/MHE mismatch rejections, cooldown/supersession, brute-force lockout, expiry, 8-way concurrent OTP verification single-use race, `LEG_TO_DESTINATION` activation, auto-confirm & employee-confirmation modes, and cross-factory blocks).
- **User Portal (`user-portal/`)**:
  - `npx ng build`: **0 errors**
  - `npx ng test --browsers=ChromeHeadless --watch=false`: **6 / 6 passed**
- **Driver Portal (`driver-portal/`)**:
  - `npx ng build`: **0 errors**
  - `npx ng test --browsers=ChromeHeadless --watch=false`: **10 / 10 passed**
