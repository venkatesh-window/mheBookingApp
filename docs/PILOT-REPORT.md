# Pilot Deployment, Dataset, GPS & Routing Validation Report

## 1. Pilot Validation Environment Status

| Control | Implementation Status | Notes & Boundaries |
| :--- | :--- | :--- |
| **Separate Pilot Configuration** | Implemented | [`appsettings.Pilot.json`](file:///c:/Users/gsven/mheBookingApp/backend/src/MHE.API/appsettings.Pilot.json) (`ContextAuth:KeyId = mhe-pilot-v1`, separate DB connection string env binding, Swagger enabled for Pilot troubleshooting) |
| **Pilot Data Isolation** | Implemented & Tested | `factories.is_pilot` flag on `Factory` + strict multi-factory token isolation guarantees Pilot test records cannot leak into non-Pilot production factories |
| **Pilot Feedback Workflow** | Implemented & Tested | Multi-portal feedback (`/api/v1/feedback`, `/api/v1/admin/pilot/feedback`) across User, Driver, and Admin portals with automatic Critical alerting |
| **Real Plant GIS / Fleet Data** | **Blocked (Pending External Data)** | Real Caterpillar plant road centerlines, bay coordinates, and vehicle rosters were not supplied; validation used clearly labelled synthetic templates in `shared/pilot-templates/PILOT_UAT_SYNTHETIC_*` |

---

## 2. Dataset & Road Routing Validation Results

- **Clean Synthetic Pilot Network**: `FactoryDatasetValidationService` verified `8` road nodes, `9` directed/undirected edges, `1` undirected connected component, `0` errors, `IsReadyForOperations = true`.
- **Negative Defect Injection Test** ([`DatasetValidation_CleanVsCorruptedDataset_DetectsDefectsWithoutSilentCorrection`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.UnitTests/Phase9GpsAndRoutingValidationTests.cs)): Correctly flagged `LOCATION_OUTSIDE_GEOFENCE`, `LOCATION_OFF_ROAD_NETWORK`, `DISCONNECTED_ROAD_COMPONENTS`, `ISOLATED_ROAD_NODE`, `EDGE_DISTANCE_GEOMETRY_MISMATCH`, and `ASSET_CAPACITY_OUT_OF_RANGE` while preserving un-mutated records (`badAsset.CapacityKg == 9000m`).
- **A\* Shortest-Path Reference Verification** ([`PilotRoadGraph_AStarValidation_EnforcesOneWay_Restricted_Weight_And_Detours`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.UnitTests/Phase9GpsAndRoutingValidationTests.cs)):
  - Route from `PN_BAY_B1` to `PN_STG_C` strictly traversed the one-way return loop (`PE_B1_J1_RETURN -> PE_J1_J2 -> PE_J2_LOOP -> PE_LOOP_STGC`, total `371.3 m` verified in PostgreSQL integration test), refusing reverse traversal of `PE_J2_B1_ONEWAY`, `PE_RESTRICTED_CRANE` (`IsRestrictedZone`), and `PE_CLOSED_MAINT` (`RoadStatus.Closed`).
  - Overweight MHE (`7,500 kg` exceeding `6,000 kg` edge cap) returned explicit `NO_VALID_ROUTE` with zero synthetic straight-line fallback.

---

## 3. GPS Behavior & Accuracy Evaluation

Measured deterministically using [`RealWorldGpsScenarios_IndoorDegradation_Drift_Loss_And_Stationary_StayBounded`](file:///c:/Users/gsven/mheBookingApp/backend/tests/MHE.UnitTests/Phase9GpsAndRoutingValidationTests.cs) and live PostgreSQL ingestion tests:

- **Indoor Degraded Reception (`accuracy = 42 m`, `+/- 18 m` multipath jitter)**: 2D Kalman filter reduced lateral RMS error to `< 70%` of raw GPS error. **Limitation:** Pure GPS filtering smooths jitter cleanly along known open corridors, but reliable sub-2m indoor positioning inside heavy shielded bays requires external UWB/BLE beacons or wheel-odometry fusion (not claimed present).
- **Single Multipath Jump (`45 m` lateral spike)**: Attenuated below `20 m` in Phase 7 unit tests and prevented from triggering premature route deviation (`3`-sample consecutive hysteresis).
- **Extended GPS Loss (`90 s` gap > `ResetTimeoutSeconds`)**: Resets Kalman state and velocity cleanly upon signal reacquisition rather than extrapolating stale velocity vectors.
- **Stationary Dock Jitter (`+/- 3.2 m`)**: Filtered displacement remains bounded `< 5.0 m` without velocity explosion.

---

## 4. Pilot Readiness Checklist

- [x] End-to-end 29-step lifecycle validated against live PostgreSQL + `DynamicDispatchWorker`
- [x] Dataset readiness validator blocks missing/disconnected/out-of-geofence errors without silent edits
- [x] A* routing enforces one-way, restricted, closed, and weight constraints cleanly
- [x] Multi-portal Pilot Feedback capture & Admin triage queue tested
- [ ] On-site Pilot validation with real plant CAD road centerlines & physical tablets *(blocked awaiting factory GIS/device provisioning)*
