# Deployment & Operations Guide — Caterpillar MHE System

## 1. Environment Reality & Verified Baseline

This workspace was implemented and verified on Windows 11 with:
- **.NET SDK 10.0** (`net10.0`)
- **PostgreSQL 18.6** (native Windows binaries; EF Core migrations applied automatically/explicitly)
- **Node.js v24.16.0** + **Angular CLI 19.2.27** (`user-portal`, `driver-portal`, `admin-portal`)

> [!NOTE]
> **Container / External Extension Status on Build Host:** Docker CLI, Redis server, and standalone PostGIS binaries were not installed on the verification host. All backend integration tests executed directly against ephemeral native PostgreSQL 18.6 instances with `Redis:Enabled = false` and `PostGisCapabilityProbe` using the indexed coordinate + Haversine SQL fallback. [`docker-compose.yml`](file:///c:/Users/gsven/mheBookingApp/infrastructure/docker-compose.yml) and [`Dockerfile.backend`](file:///c:/Users/gsven/mheBookingApp/infrastructure/Dockerfile.backend) are provided as production/Linux deployment manifests and require validation in a target Docker host before go-live.

---

## 2. Configuration Keys & Environment Variables

Settings in [`appsettings.json`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/appsettings.json) intentionally leave sensitive values blank (`""`). Supply them via environment variables (double underscore `__` separator) or User Secrets:

| Key | Requirement | Notes |
| :--- | :--- | :--- |
| `ConnectionStrings__DefaultConnection` | **Required** | PostgreSQL connection string (`Host=...;Port=5432;Database=mhe_booking;Username=...;Password=...`) |
| `ContextAuth__SigningKey` | **Required (>= 32 chars)** | HMAC-SHA256 key signing provisioned context tokens |
| `ContextAuth__AdminBootstrapKey` | **Required** | Secret header (`X-Admin-Bootstrap-Key`) for unscoped Super Admin bootstrapping |
| `Otp__Pepper` | Recommended | Dedicated key for Pickup OTP HMAC-SHA256 (falls back to `ContextAuth:SigningKey` if unset) |
| `Redis__Enabled` | `false` / `true` | Enables Redis hot telemetry cache and SignalR backplane (`Redis__ConnectionString`) |
| `Cors__AllowedOrigins__0..2` | Portal Origins | Defaults to `http://localhost:4200`, `http://localhost:4201`, `http://localhost:4202` |
| `Swagger__Enabled` | `false` in Prod | Defaults to `false` in `appsettings.json`, `true` in `appsettings.Development.json` |
| `DisableBackgroundWorkers` | `false` in Prod | Set `false` so `DynamicDispatchWorker` runs the 13-second radius expansion loop |

---

## 3. Native Local / On-Premise Windows Runbook

### 3.1 Database & EF Core Migrations
Ensure PostgreSQL 17/18 is running and an empty target database (e.g., `mhe_booking`) exists:
```powershell
cd c:\Users\gsven\mheBookingApp\backend
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5432;Database=mhe_booking;Username=postgres;Password=<PASSWORD>"
$env:ContextAuth__SigningKey = "<32+_CHAR_SIGNING_SECRET>"
$env:ContextAuth__AdminBootstrapKey = "<BOOTSTRAP_ADMIN_SECRET>"

dotnet ef database update --project src\MHE.Infrastructure --startup-project src\MHE.API
```

Applied migrations (in chronological order):
1. `20261208032845_InitialCreate`
2. `20261208040539_Phase5RoutingAndTrackingEnhancements`
3. `20261208045749_Phase6PickupOtpAndDeliveryVerification`
4. `20261208050738_Phase7KalmanAndHmmViterbiTracking`
5. `20261208052319_Phase8AdminOperationsAndAlerts`

### 3.2 Start Centralized Backend (`MHE.API`)
```powershell
cd c:\Users\gsven\mheBookingApp\backend
dotnet run --project src\MHE.API\MHE.API.csproj --urls http://localhost:5100
```

### 3.3 Start Independent Angular 19 Portals
Run each portal in its own terminal:
```powershell
# 1. User Portal (port 4200)
cd c:\Users\gsven\mheBookingApp\user-portal
npm start

# 2. Driver Portal (port 4201)
cd c:\Users\gsven\mheBookingApp\driver-portal
npm start

# 3. Admin & Operations Portal (port 4202)
cd c:\Users\gsven\mheBookingApp\admin-portal
npm start
```
Production static builds (`npx ng build`) emit standalone bundles into each portal's `dist/` directory for hosting behind IIS, Nginx, or Caddy.

---

## 4. Containerized Deployment (Optional Linux / Docker Host)

[`docker-compose.yml`](file:///c:/Users/gsven/mheBookingApp/infrastructure/docker-compose.yml) defines:
- `postgres` (`postgis/postgis:17-3.5-alpine` on port `5432`)
- `redis` (`redis:7-alpine` on port `6379`)
- `backend` (built via [`Dockerfile.backend`](file:///c:/Users/gsven/mheBookingApp/infrastructure/Dockerfile.backend), exposed on `5100 -> 8080`, `Redis__Enabled=true`)

Set required environment variables in `infrastructure/.env` (`POSTGRES_PASSWORD`, `MHE_CONTEXT_SIGNING_KEY`, `MHE_ADMIN_BOOTSTRAP_KEY`) and launch:
```bash
cd infrastructure
docker compose up -d --build
```
Serve the built static bundles (`user-portal/dist`, `driver-portal/dist`, `admin-portal/dist`) via TLS-terminating reverse proxy with WebSocket upgrade headers enabled for `/hubs/*`.

---

## 5. Factory Onboarding Sequence (Post-Deployment)

1. Connect to **Admin Portal** (`http://localhost:4202`) using Super Admin Bootstrap Key (`X-Admin-Bootstrap-Key`).
2. Create Factory (`POST /api/v1/admin/factories`) with factory center coordinates and geofence radius.
3. Under **Fleet & Roads** (or `/api/v1/admin/import/*` CSV/JSON bulk endpoints):
   - Create MHE Types and operational MHE Assets.
   - Register Drivers, active factory assignments, and MHE Qualifications.
   - Import Factory Locations (`PICKUP`/`DROP` docks/bays) and Road Network (`FactoryRoadNodes` + `FactoryRoadEdges`).
   - Run **Validate Road Network** (`GET /api/v1/admin/road-network/validate`) to verify `IsHealthy == true` and zero disconnected nodes or unreachable docks.
4. Under **Dispatch & Access**:
   - Configure factory parameters (`InitialRadiusMeters`, `ExpansionIntervalSeconds`, `MaxRadiusMeters`, OTP TTL/cooldown/lockout, geofences, `RequireEmployeeDeliveryConfirmation`).
   - Provision signed context tokens (`USER_PORTAL`, `DRIVER_PORTAL`, `FACTORY_ADMIN`, `DISPATCH_OPERATOR`, `FLEET_MANAGER`, `READ_ONLY_AUDITOR`).

---

## 6. Health Checks & Telemetry

- `GET /health/live` — ASP.NET process liveness (`200 Healthy`).
- `GET /health/ready` — PostgreSQL readiness probe (`AddNpgSql`) plus `DispatchAndIntegrationHealthCheck` (verifies `DynamicDispatchWorker` heartbeat age <= 30s when enabled and all integration circuit breakers closed; returns `Degraded` if worker heartbeat stalls or a circuit opens).
- `GET /health` — Combined readiness + liveness endpoint.
- `GET /api/v1/admin/system/health-metrics` — Returns real DB connection probe latency (ms), PostGIS capability status, Redis flag, active tracking sessions count, open alert count, process uptime, and environment name.
- **Production Artifacts**:
  - [`appsettings.Production.json`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/appsettings.Production.json) (zero hardcoded secrets, Swagger off, Redis enabled).
  - [`nginx.prod.conf`](file:///c:/Users/gsven/mheBookingApp/infrastructure/nginx/nginx.prod.conf) (HTTPS TLS termination + SignalR WebSockets).
  - [`backup-restore-postgres.ps1`](file:///c:/Users/gsven/mheBookingApp/infrastructure/scripts/backup-restore-postgres.ps1) (`pg_dump` / `pg_restore` automation).
- **Metrics**: `System.Diagnostics.Metrics.Meter("MHE.Platform", "1.0.0")` exposes counters/histograms for `mhe.bookings.created`, `mhe.bookings.completed`, `mhe.security.otp_lockouts`, `mhe.tracking.route_deviations`, `mhe.tracking.gps_points_processed`, `mhe.tracking.pipeline_latency_ms`, and `mhe.operations.alerts_raised` for OpenTelemetry / `dotnet-counters` collection.
- **Logs**: Structured Serilog JSON (`CompactJsonFormatter`) with `TraceId`, `CorrelationId`, `Application`.
