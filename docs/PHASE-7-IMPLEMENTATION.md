# Phase 7 Implementation — Advanced GPS Processing, Kalman Filter, HMM & Viterbi Map Matching

## Summary

Phase 7 upgrades real-time GPS ingestion (`TrackingIngestionService`) into a dedicated, deterministic noise-filtering and topological map-matching pipeline (`DriverTrackingPipelineService`) using a 4-state Constant-Velocity 2D Kalman Filter followed by Hidden Markov Model (HMM) emission/transition scoring and sliding-window log-space Viterbi dynamic programming, while strictly preserving raw GPS inputs separately in PostgreSQL.

---

## 1. Pipeline Architecture

```
Raw GPS Fix
  └─> Input Validation & ClientPointId Deduplication
        └─> Out-of-order / Delayed Backfill?
              ├─ Yes -> One-shot HMM spatial match (protects live Kalman velocities)
              └─ No  -> 4-State Constant-Velocity 2D Kalman Filter (x, y, vx, vy)
                          └─> Candidate Road Segment Selection (MHE constraints & one-way aware)
                                └─> HMM Emission + Exponential Transition Log-Probabilities
                                      └─> Sliding-Window Log-Space Viterbi DP Decoding
                                            └─> Confidence Check (Low-confidence fallback to Kalman)
                                                  └─> Persist Raw + Filtered + Matched GPS
                                                        └─> ETA, Deviation Check & SignalR Push
```

---

## 2. Mathematical Implementation

- **2D Constant-Velocity Kalman Filter (`MHE.Domain/Tracking/KalmanGpsFilter2D.cs`)**:
  - Local metric tangent-plane projection `(x_m, y_m)` anchored at driver state origin via `GeoMath.ToLocalMeters` / `FromLocalMeters`.
  - State vector $\mathbf{x} = [x, y, v_x, v_y]^T$ with transition matrix $F(\Delta t)$, continuous white-noise acceleration process covariance $Q(\Delta t)$, accuracy-adaptive measurement covariance $R = \sigma_r^2 I_2$, and symmetric Joseph-form covariance update $P = (I - KH)P(I - KH)^T + KRK^T$.
  - Single-epoch multipath outlier attenuation paired with consecutive directional maneuver detection so genuine turns converge swiftly while single spikes do not trigger false off-route alarms.
  - Automatic reset after configurable inactivity gaps (`KalmanResetTimeoutSeconds`, default `60s`).
- **HMM + Sliding-Window Viterbi Map Matcher (`MHE.Domain/Tracking/HmmMapMatcher.cs`)**:
  - Selects navigable candidate segments respecting `MheRoutingConstraints` (road closures, one-way rules, restricted zones, allowed MHE types, weight/height/width limits).
  - **Emission probability**: Gaussian observation likelihood on perpendicular distance plus heading-alignment log-bonus when speed >= `0.4 m/s`.
  - **Transition probability** (Newson & Krumm exponential model): evaluates $\Delta = |d_{\text{route}} - d_{\text{gc}}|$ where $d_{\text{route}}$ is computed with bounded directed Dijkstra over `RoadGraph`.
  - **Log-space Viterbi DP** across `HmmViterbiWindowSize` (default `8`) observations computes optimal segment sequence and normalized confidence $\in [0, 1]$. Low-confidence/off-network readings preserve `KALMAN_LOW_CONFIDENCE` filtered coordinates without false cross-aisle snapping.

---

## 3. Database & API Extensions

Migration: `backend/src/MHE.Infrastructure/Persistence/Migrations/20261208050738_Phase7KalmanAndHmmViterbiTracking.cs`

- Added to `driver_locations` (`DriverLocation`):
  - `matched_latitude`, `matched_longitude`, `kalman_velocity_x_mps`, `kalman_velocity_y_mps`, `map_match_confidence`, `processing_mode`, `pipeline_latency_ms`.
- `raw_latitude` and `raw_longitude` remain permanently preserved in PostgreSQL for audit & diagnostics.
- `DriverAvailability`, SignalR `DriverLocationUpdated`, `TrackingSnapshotDto`, and `DriverLocationHistoryItemDto` surface processed position (`latitude`, `longitude`) alongside `rawLatitude`, `rawLongitude`, `filteredLatitude`, `filteredLongitude`, `matchedLatitude`, `matchedLongitude`, `mapMatchConfidence`, and `processingMode`.
- User Portal (`LiveTrackingComponent`) and Driver Portal (`ActiveTripComponent`) display Kalman/HMM pipeline status and confidence percentages live on map tracking views.

---

## 4. Verification Results

Executed immediately after Phase 7 completion:

- **Backend (`dotnet test MHE.sln`)**:
  - `MHE.UnitTests`: **43 / 43 passed** (`KalmanAndHmmViterbiTests` verifies RMS noise reduction `< 65%` of raw GPS, single 45m outlier attenuation, reset timeout, one-way parallel aisle disambiguation, intersection turn vs closed road rejection, off-network low confidence, and 1,000-epoch synthetic sequence evaluation `>= 90%` accuracy at `< 5 ms` mean latency).
  - `MHE.IntegrationTests` (PostgreSQL 18.6): **13 / 13 passed** (`Phase7TrackingPipelineIntegrationTests` confirms raw+filtered+matched persistence, single-spike false deviation suppression, SignalR/snapshot telemetry fields, and full Phase 5 & Phase 6 regression safety).
- **User Portal**: `npx ng build` (0 errors), ChromeHeadless Karma **6 / 6 passed**.
- **Driver Portal**: `npx ng build` (0 errors), ChromeHeadless Karma **10 / 10 passed**.
