# Phase 3 Implementation Summary — Independent Angular 19 Portals

## 1. Architectural Separation

Two **completely independent** Angular 19 (`^19.2.0`) standalone applications were built from scratch and configured on separate ports communicating with the single centralized `.NET 10` backend:

1. **`user-portal/`** (port `4200`) — Factory employee MHE booking and live tracking console.
2. **`driver-portal/`** (port `4201`) — MHE operator dispatch feed, job acceptance/rejection, yard navigation, and offline-tolerant GPS terminal.

Neither application imports source modules from the other, and neither renders a username/password login screen. Both rely on factory/device **provisioned context tokens** (`Authorization: Bearer <token>`) loaded via URL `?contextToken=`, runtime config globals (`window.__MHE_USER_CONFIG__` / `window.__MHE_DRIVER_CONFIG__`), or device-provisioning token setup screens.

---

## 2. User Portal (`user-portal/`)

- **Core Services & Auth**:
  - `FactoryContextStore` + `factoryContextInterceptor` (automatically attaches provisioned Bearer token and surfaces `401`/`403` factory-context errors).
  - `UserPortalApiService` (typed REST client + `Idempotency-Key` generation for booking creation).
  - `UserSignalRService` (`/hubs/booking` & `/hubs/tracking` real-time subscriptions: `BookingSearchProgress`, `BookingAccepted`, `BookingStatusChanged`, `NoDriverFound`, `DriverLocationUpdated`, `PickupOtpIssued`, `DeliveryCompleted`).
- **Shared Components**:
  - `FactoryMapComponent` (Leaflet map rendering geofence radius circles, active dispatch search rings, factory bay pins, pickup/drop markers, live MHE markers, interactive pickup/drop click-to-select, and explicit `NO_VALID_ROUTE` overlay banner when no Phase 5 road graph exists).
  - `LocationComboboxComponent` (custom keyboard-accessible searchable location picker — avoids native `<select>` elements).
  - `IndustrialIconComponent` (crisp inline SVGs; zero emojis).
- **Standalone Routes (`app.routes.ts`)**:
  - `/` (`HomeBookingComponent`): Immediate & Scheduled booking form, interactive map click-to-select, searchable pickup/drop comboboxes, live MHE category availability cards (`availableUnitCount`, `qualifiedOnlineDriverCount`), and capacity validation.
  - `/bookings/:id/dispatch` (`DispatchSearchComponent`): Visualizes expanding 13s search radius, server-synced countdown (`NextRadiusExpansionAt`), pre-pickup `Cancel Request`, and `Retry Driver Search` when `DRIVER_NOT_FOUND`.
  - `/bookings/:id/track` (`LiveTrackingComponent`): Live Leaflet vehicle tracking overlay, OTP display integration slot (Phase 6), delivery confirmation modal, and issue reporting (`ReportIssue`).
  - `/history` (`BookingHistoryComponent`): Factory booking history list with status filter pills and quick navigation back to dispatch/tracking.

---

## 3. Driver Portal (`driver-portal/`)

- **Core Services, Offline Queue & Auth**:
  - `DriverContextStore` + `driverContextInterceptor` (tracks provisioned driver context token, browser `online`/`offline` state, and device profile).
  - `DriverPortalApiService` (profile, availability toggle, pending offers, atomic `acceptBooking` with `Idempotency-Key`, `rejectBooking`, `reportIssue`, single & batch telemetry).
  - `OfflineGpsQueueService` (IndexedDB database `cat_mhe_driver_offline_db` store `gps_points`; queues telemetry points automatically when offline or unreachable, sorts chronologically by `clientTimestampUtc`, and flushes via idempotent `POST /api/v1/tracking/locations/batch` when connectivity or SignalR recovers).
  - `DriverSignalRService` (`/hubs/driver` with automatic reconnect, 10s heartbeat loop when active, `NewBookingRequest`, `BookingOfferClosed`, and `BookingStatusChanged`).
- **Shared & Feature Components**:
  - `DriverMapComponent` (independent Leaflet yard map rendering vehicle marker, pickup, drop, route overlay, and Phase 5 `NO_VALID_ROUTE` banner).
  - `DriverIconComponent` (independent inline SVG icon set; zero emojis).
  - `/` (`DriverHomeComponent`): Connectivity/offline GPS telemetry bar, active trip resume banner, duty availability segmented toggle (`AVAILABLE`, `ON_TRIP`, `ON_BREAK`, `OFFLINE`), checked-out MHE asset display, live incoming booking offers with inline radio-pill rejection reasons, atomic `Accept Job`, and shift log.
  - `/trip/:bookingId` (`ActiveTripComponent`): Yard navigation map, browser `navigator.geolocation.watchPosition` + manual yard GPS transmitter wired through `OfflineGpsQueueService`, Phase 6 OTP/delivery gating notice (Driver Portal never stores or receives plaintext Pickup OTPs), and delay/blockage reporter.

---

## 4. Verified Builds & Unit Tests

- **`user-portal`**:
  - `npx ng build` succeeded with exit code `0` (`dist/user-portal`). (2 non-fatal Angular budget/CommonJS warnings: `home-booking.component.ts` CSS `4.31 kB` vs `4.00 kB` budget warning under `8 kB` error limit; CommonJS `leaflet`).
  - `npx ng test --browsers=ChromeHeadless --watch=false` passed **3 / 3** unit specs (`AppComponent` and `HomeBookingComponent`).
- **`driver-portal`**:
  - `npx ng build` succeeded with exit code `0` (`dist/driver-portal`). (2 non-fatal Angular budget/CommonJS warnings: `driver-home.component.ts` CSS `5.17 kB` vs `4.00 kB` budget warning under `8 kB` error limit; CommonJS `leaflet`).
  - `npx ng test --browsers=ChromeHeadless --watch=false` passed **6 / 6** unit specs (`AppComponent`, IndexedDB `OfflineGpsQueueService`, and `DriverHomeComponent` SignalR/accept flows).
