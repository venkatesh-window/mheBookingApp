# Performance & Latency Verification Report — Caterpillar MHE System

## 1. Test Environment & Scope

- **Host OS & Runtime**: Windows 11, `.NET 10.0.15` (`Debug` test configuration, in-process ASP.NET Core `WebApplicationFactory` `TestServer` + real TCP PostgreSQL connections)
- **Database**: Ephemeral local **PostgreSQL 18.6** instance per test collection (`PostgresTestClusterFixture`), executing all 5 EF Core migrations (`Redis:Enabled = false`, PostGIS binary absent -> indexed coordinate bounding box + SQL Haversine fallback)
- **Test Suites Executed**:
  - `MHE.UnitTests`: **43 / 43 passed** (`1.6696 s` total execution time)
  - `MHE.IntegrationTests`: **16 / 16 passed** (`1.9874 min` total execution time)

> [!NOTE]
> Multi-node cluster soak tests with external Redis and PostGIS containers were not run on this build host because Docker CLI, Redis server, and PostGIS binaries are not installed locally. All numbers below are directly measured from `MHE.UnitTests` and `MHE.IntegrationTests` runs after the final code edit.

---

## 2. Algorithm CPU Micro-Benchmark (`MHE.UnitTests`)

Measured inside [`KalmanAndHmmViterbiTests.SyntheticEvaluation_1000SequentialEpochs_HighAccuracy_AndLowLatency`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.UnitTests/KalmanAndHmmViterbiTests.cs):

| Benchmark | Workload | Observed Wall Time | Throughput / Notes |
| :--- | :--- | :--- | :--- |
| **Kalman 2D + HMM/Viterbi Pipeline** | 1,000 sequential epochs over multi-aisle factory road network (`window = 8`) | **148 ms** (including xUnit test assertions) | ~**0.15 ms / epoch** in memory; verified `>= 90%` map-match accuracy and RMS noise `< 65%` of raw GPS |
| **A* Shortest-Path Suite (15 specs)** | Connected graph, one-way detours, speed modes, clearance/weight/height filters | **1 – 91 ms per test** (most `<= 7 ms`) | Deterministic admissible/consistent heuristic |

---

## 3. End-to-End API + PostgreSQL Latency Profile (`MHE.IntegrationTests`)

Measured via Serilog `RequestLoggingMiddleware` (`ElapsedMilliseconds`) inside [`OperationalLatencyProfile_BookingDispatchTrackingDashboard_MeetsIndustrialSlas`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.IntegrationTests/Phase8AdminOperationsAndHardeningTests.cs):

| Operation / Endpoint | Sample Size | Observed Min | Observed Median / Mean | Observed Max / p95 | SLA Target (Integration) |
| :--- | :---: | :---: | :---: | :---: | :--- |
| `POST /api/v1/bookings` (Create + Dispatch Init) | 1 | — | **90.93 ms** | 90.93 ms | `< 3,000 ms` (PASS) |
| `POST /api/v1/driver/bookings/{id}/accept` (`FOR UPDATE` Locks + A* `LEG_TO_PICKUP`) | 1 | — | **108.20 ms** | 108.20 ms | `< 3,000 ms` (PASS) |
| `POST /api/v1/tracking/location` — Cold first point (JIT/graph warm-up) | 1 | — | — | **358.56 ms** | — |
| `POST /api/v1/tracking/location` — Steady-state (#2–#15: Kalman + HMM + ETA + Dev + DB + SignalR) | 14 | **27.36 ms** | **32.31 ms** median | **55.85 ms** max/p95 | `< 1,500 ms` (PASS) |
| `POST /api/v1/driver/bookings/{id}/arrive-pickup` (Geofence + CSPRNG/HMAC OTP) | 1 | — | **51.77 ms** | 51.77 ms | PASS |
| `GET /api/v1/bookings/{id}/pickup-otp` (`OtpDisplayVault` AES-GCM unseal) | 1 | — | **24.69 ms** | 24.69 ms | PASS |
| `POST /api/v1/driver/bookings/{id}/verify-otp` (Constant-time HMAC + Pickup -> Drop A*) | 1 | — | **70.50 ms** | 70.50 ms | `< 3,000 ms` (PASS) |
| `GET /api/v1/admin/dashboard` (Live DB operational aggregations) | 10 | **10.98 ms** | **18.21 ms** mean | **31.89 ms** max | `< 1,000 ms` (PASS) |

### Steady-State Tracking Point Series (Epochs #2–#15, ms)
`[50.15, 55.85, 35.52, 32.03, 29.23, 32.47, 33.85, 27.36, 43.68, 31.70, 32.14, 30.43, 28.69, 34.96]`

---

## 4. Concurrency Burst, Race Protection & Restart Recovery

Measured in [`ConcurrencyLoadBurst_And_BackendRestartRecovery_PreserveOperationalIntegrity`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.IntegrationTests/Phase8AdminOperationsAndHardeningTests.cs) and [`EndToEnd_RadiusExpansion_SignalR_AtomicConcurrentAcceptance_And_MheIsolation`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.IntegrationTests/Phase4DispatchAndConcurrencyIntegrationTests.cs):

- **6-Way Concurrent Booking Burst (`POST /api/v1/bookings`)**: All 6 requests completed cleanly with `201 Created` in `[96.90, 212.39, 216.54, 227.76, 243.41, 307.17] ms`.
- **Concurrent Acceptance & Double-Booking Prevention**: Multi-driver parallel `/accept` and 8-way parallel `/verify-otp` race tests verified exactly **1 winner** (`200 OK`) while all losing attempts cleanly returned `409 Conflict` / `404`.
- **Restart Continuity**: Shutting down ASP.NET Core instance 1 mid-trip (`OTP_PENDING` + 5 `SEARCHING_FOR_DRIVER` bookings) and booting a fresh backend instance 2 against PostgreSQL preserved all `6` active bookings and `6` operational MHE units (`GET /api/v1/admin/dashboard`: `98.59 ms`).

---

## 5. Bottlenecks & Scaling Recommendations

1. **First-Request Tracking Cold Path (~359 ms vs ~32 ms steady-state)**: Caused by initial EF Core / Npgsql plan warm-up and loading the factory road graph into `IMemoryCache`; mitigated in production by readiness warm-up or persistent graph cache.
2. **Hot Telemetry Storage (`Redis:Enabled`)**: Enabling Redis offloads frequent Kalman filter state updates and SignalR group fan-out from PostgreSQL/process memory across horizontal backend pods.
3. **PostGIS GiST Indexes**: Running PostgreSQL with the `postgis` extension in production automatically switches `PostGisCapabilityProbe` from bounding-box + Haversine SQL to native `ST_DWithin` / `GiST` index plans for large multi-factory fleets.

---

## 6. Phase 12 Concurrency Burst, SplitQuery Optimization & Disaster Recovery Benchmark

Measured inside [`Phase12ProductionAndDrTests`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.IntegrationTests/Phase12ProductionAndDrTests.cs) after switching Npgsql EF Core to `QuerySplittingBehavior.SplitQuery`:

| Metric | Workload | Measured Output (Local Host PostgreSQL 18.6) |
|---|---|---|
| **70-Op Concurrency Burst** | 40 concurrent reads (`locations`/`dashboard`) + 15 concurrent `POST /bookings` + 15 concurrent `POST /tracking/location` | **2,935 ms total (`23.84 ops/sec`)**, **0 errors** |
| **Read P50 / P95** | 40 concurrent read calls | **1,018.97 ms P50 / 1,712.53 ms P95** |
| **Booking Creation P50 / P95** | 15 concurrent booking writes | **602.76 ms P50 / 683.20 ms P95** |
| **Tracking Pipeline P50 / P95** | 15 concurrent Kalman+HMM ingestions | **266.20 ms P50 / 435.67 ms P95** |
| **Process Memory Stability** | Working set before vs after 70 concurrent ops | **205.3 MB -> 205.5 MB** (+0.2 MB) |
| **DR Backup + Restore RTO** | `pg_dump -F c` + `createdb` + `pg_restore` on live schema/data | **Backup: 868 ms (`140,477 bytes`), Restore: 2,846 ms** (100% row parity) |

> [!NOTE]
> These measurements demonstrate single-host in-process concurrency on PostgreSQL 18.6. They do not represent multi-thousand-user enterprise cluster capacity (which requires staged multi-pod deployment with Redis and PostGIS hardware benchmarks).
