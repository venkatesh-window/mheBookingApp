# OPERATIONS & MONITORING RUNBOOK

## Service Architecture & Health Endpoints
- **`GET /health/live`**: Process liveness probe (`self`). Returns `200 OK` if ASP.NET Core Kestrel is responsive.
- **`GET /health/ready`**: Full readiness probe checking PostgreSQL (`AddNpgSql`) and `dispatch_and_integrations` (`DispatchAndIntegrationHealthCheck`: verifies `DynamicDispatchWorker` heartbeat age `<= 30s` when background workers are enabled and checks all integration circuit breakers).
- **`GET /health`**: Combined liveness + readiness check.
- **`GET /api/v1/admin/system/health-metrics`**: Live DB ping latency (ms), PostGIS extension status, Redis flag, active tracking sessions, open alerts count, and uptime.
- **`GET /api/v1/admin/integrations/overview`**: OIDC Auth readiness, per-domain adapter modes, circuit breaker states (`CLOSED`/`OPEN`/`HALF_OPEN`), last sync watermark, and pending dead-letter count.

## Common Operational Scenarios

### 1. Dynamic Dispatch Worker Delayed or Degraded
- **Symptom**: `/health/ready` reports `Degraded` (`DynamicDispatchWorker heartbeat stale`) or immediate bookings stall in `SEARCHING_FOR_DRIVER`.
- **Action**:
  1. Check Serilog JSON logs for database lock contention or unhandled exceptions inside `DynamicDispatchWorker`.
  2. Verify PostgreSQL connection health via `/api/v1/admin/system/health-metrics`.
  3. Inspect stalled bookings and adjust `InitialRadiusMeters` / `ExpansionIntervalSeconds` in Admin Portal -> **Settings** (never lower below 5s in high load).

### 2. Integration Circuit Breaker Open (`CIRCUIT_OPEN`)
- **Symptom**: `/health/ready` reports `Degraded` for `EmployeeDirectory`, `DriverRoster`, `MheInventory`, `Maintenance`, or `Notifications`.
- **Action**:
  1. Inspect `/api/v1/admin/integrations/dead-letters` (or Admin Portal -> **Settings -> Enterprise OIDC & Integrations**).
  2. Verify upstream corporate API reachability and credentials.
  3. Circuit resets to `HALF_OPEN` automatically after `CircuitOpenSeconds` (default 60s); trigger manual sync or retry dead-lettered items via `POST /api/v1/admin/integrations/dead-letters/{id}/retry`.

### 3. MHE Asset Blocked by Maintenance Work Order
- **Symptom**: `OperationalAlert` (`MAINTENANCE_BLOCK`) raised and new immediate bookings reject `409 NO_OPERATIONAL_MHE` if all compatible units are blocked.
- **Action**: Confirm work order resolution in Maintenance system (run Maintenance sync or update MHE status in **Fleet & Roads** after safety clearance).

### 4. Kiosk / Driver Tablet Compromise
- **Action**: Open Admin Portal -> **Settings -> Dispatch Policy & Tokens**, click **Revoke** on the compromised `ProvisionedContext` (or `POST /api/v1/auth/enterprise/logout`), and clear browser IndexedDB on the physical tablet before re-provisioning.
