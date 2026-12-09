# PHASE 11 — OPERATIONAL OPTIMIZATION, UTILIZATION INTELLIGENCE & ADVANCED ANALYTICS

## Status
**Completed & Verified** (`MHE.UnitTests` 53/53, `Phase11OperationalIntelligenceTests` 1/1 against PostgreSQL 18.6, `admin-portal` build + 5/5 ChromeHeadless Karma specs).

## Implemented Capabilities

1. **Interval-Merged MHE Time-State Utilization (`OperationalIntelligenceService`, `OperationalIntelligenceRepository`)**:
   - Computes exact fleet and per-asset breakdowns across `AssignedEnRouteSeconds`, `OperatingLoadedSeconds`, `IdleAvailableSeconds`, and `MaintenanceUnavailableSeconds` over configurable `[fromUtc, toUtc]` and optional `mheTypeId` filters.
   - Merges overlapping intervals cleanly via `OperationalIntelligenceMath.SumMergedDurationSeconds` so utilization percentages never exceed 100% or double-count concurrent records.
   - Identifies peak utilization hours and underutilized operational assets (`< 20%`).

2. **Balanced Driver Performance & Workload Fairness**:
   - Calculates completed trips, merged active trip minutes, dispatch response latency, off-route deviation counts, reliable GPS sample rates, and fleet-wide **Workload Balance Coefficient of Variation (CV)** classified into `BALANCED` (`<= 0.25`), `MODERATE_SKEW`, or `IMBALANCED` (`> 0.55`).

3. **Demand Pattern, Dispatch Efficiency & Route Distance Quality Analytics**:
   - Hourly (`00..23 UTC`) and day-of-week demand histograms, top pickup zones, MHE category share, and scheduled lead-time averages.
   - Dispatch avg + P95 search latency, Attempt 1 vs Attempt 2+ acceptance ratios, no-driver-found rate, and offer acceptance rate — strictly excluding cancelled bookings.
   - Planned vs actual distance variance excluding corrupt GPS points (`AccuracyMeters > UnreliableAccuracyCutoffMeters`), low HMM confidence (`MapMatchConfidence < HmmLowConfidenceThreshold`), and impossible speed teleports (`> 25 m/s`), alongside edge-level deviation hotspots.

4. **Admin-Approval Dispatch Advisories, Explainable Recommendations & Data Quality Audit**:
   - Generates explainable operational recommendations (`STAFFING_PEAK_GAP`, `FLEET_SATURATION`, `REALLOCATE_UNDERUTILIZED_MHE`, `WORKLOAD_IMBALANCE`, `CORRIDOR_CONGESTION_OR_OBSTRUCTION`) with exact mathematical evidence strings.
   - Surfaces **advisory dispatch policy adjustments** (`WIDEN_INITIAL_RADIUS`, `ACCELERATE_EXPANSION_CADENCE`) that **never mutate settings automatically**; admins must explicitly approve via `POST /api/v1/admin/analytics/dispatch-advisories/apply`, creating an audit entry (`DISPATCH_ADVISORY_APPLIED`).
   - Returns an explicit `AnalyticsDataQualityReportDto` auditing every excluded cancelled booking, corrupt GPS point, low-confidence map match, and teleport segment.

5. **Chronologically Backtested & Data-Gated Demand Forecasting**:
   - Evaluates an 80/20 chronological split comparing `SeasonalHourlyMovingAverage` (time-of-day seasonal profile + bounded linear trend) against `NaiveTrailingMeanBaseline` using holdout **MAE** and **RMSE**.
   - **Strict Gating**: When factory history contains fewer than 7 active days or fewer than 14 hourly buckets, returns `INSUFFICIENT_HISTORICAL_DATA` with an empty forecast list rather than fabricated numbers. Returns `POOR_BACKTEST_ACCURACY` if holdout RMSE fails to track baseline within `1.15x`.

6. **Admin Portal UI (`ReportsAnalyticsComponent`)**:
   - Segmented tabs (`Executive Summary | Optimization Intelligence | Demand Forecast & Backtest`) with MHE category pill filters, hourly demand charts, asset time-state tables, advisory approval button, data quality exclusions, and backtest metrics (zero `<select>`, zero emojis).
