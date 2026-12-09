# RELEASE NOTES — CATERPILLAR MHE BOOKING, DISPATCH & LIVE TRACKING (v1.0.0 — PHASES 1–12)

## Summary of Delivered Capabilities
- **Phases 1–8**: Clean Architecture `.NET 10` modular monolith + PostgreSQL 18 EF Core schema + SignalR real-time hubs (`BookingHub`, `DriverHub`, `TrackingHub`) + three independent Angular 19 portals (`user-portal/`, `driver-portal/`, `admin-portal/`) + 13-second expanding-radius dispatch + A* shortest-path road-network routing + 2D Kalman & HMM/Viterbi map matching + CSPRNG/HMAC Pickup OTP + RBAC operations console.
- **Phase 9**: Synthetic Pilot UAT dataset & config (`appsettings.Pilot.json`), factory dataset audit (`GET /api/v1/admin/validation/dataset-report`), JSONB empty-CSV-field sanitization fix, bidirectional `PilotFeedback` capture & Admin triage, and full 29-step pilot E2E PostgreSQL validation.
- **Phase 10**: Enterprise OIDC/OAuth2 JWT authentication & claim mapping (`OidcExternalIdentityService`), revocable session exchange/logout, pluggable adapters (`EmployeeDirectory`, `DriverRoster`, `MheInventory`, `Maintenance`, multi-channel `Notifications`) with circuit breakers, retries, dead-letter queue replay, conflict-safe sync (`MaintenanceBlock` dispatch protection), and Production sandbox guards.
- **Phase 11**: Interval-merged time-state MHE utilization, Driver Workload Balance CV, demand patterns, dispatch efficiency & admin-approved policy advisories, GPS-quality-filtered route distance variance, explainable recommendations, data-quality exclusions audit, and chronologically backtested & history-gated demand forecasting.
- **Phase 12**: `appsettings.Production.json`, production secret/CORS/sandbox fail-fast validation, non-root `Dockerfile.backend`, TLS `nginx.prod.conf`, `DispatchAndIntegrationHealthCheck`, Npgsql `SplitQuery` optimization, `TrackingIngestionService` `Guid.Empty` concurrency fix, PostgreSQL `pg_dump`/`pg_restore` DR automation & verification, concurrency benchmarks, and complete operations/user guides.

## Latest Verified Full-Stack Test Run
- `dotnet restore backend/MHE.sln` + `dotnet build backend/MHE.sln --no-restore`: **0 errors**
- `MHE.UnitTests`: **53 / 53 passed** (`0 failed`, `0 skipped`, `915 ms`)
- `MHE.IntegrationTests` (PostgreSQL 18.6): **23 / 23 passed** (`0 failed`, `0 skipped`, `2m 26s`)
- `user-portal`: `ng build` clean (`411.54 kB`), ChromeHeadless Karma **6 / 6 passed**
- `driver-portal`: `ng build` clean (`340.68 kB`), ChromeHeadless Karma **10 / 10 passed**
- `admin-portal`: `ng build` clean (`638.96 kB`), ChromeHeadless Karma **5 / 5 passed**
- UI Hygiene Check (`user-portal/src`, `driver-portal/src`, `admin-portal/src`): **0 `<select>` tags, 0 emojis**
