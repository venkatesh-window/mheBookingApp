# OPERATIONAL ANALYTICS METRICS & FORMULAS REFERENCE

| Metric | Exact Formula / Rule | Data Quality Exclusions |
|---|---|---|
| **MHE Fleet Utilization (%)** | `Merged(EnRoute + Loaded Sec) / (Window Sec - Merged Maintenance Sec) * 100` (capped `[0, 100]`) | Cancelled bookings excluded; overlapping assignments deduplicated |
| **Workload Balance Index (CV)** | `StdDev(Driver Active Minutes) / Mean(Driver Active Minutes)` (`<=0.25` Balanced, `>0.55` Imbalanced) | Cancelled trips excluded |
| **Dispatch P95 Latency (s)** | 95th percentile of `(AcceptedAt - DispatchStartedAt)` across non-cancelled bookings | Cancelled and missing-timestamp bookings excluded |
| **Clean Route Distance Variance (%)** | `(ActualCleanMeters - PlannedMeters) / PlannedMeters * 100` | Points with `Accuracy > 120m`, `MapConfidence < 0.35`, segment speed `> 25m/s`, or trips with `<2` clean GPS points |
| **Demand Forecast Backtest** | 80% chronological train / 20% holdout MAE & RMSE vs `NaiveTrailingMeanBaseline` | Gated to `>= 7` active days and `>= 14` hourly buckets; `INSUFFICIENT_HISTORICAL_DATA` below threshold |

## Phase 11 Endpoints (`/api/v1/admin/analytics`)
- `GET /api/v1/admin/analytics/intelligence?fromUtc=&toUtc=&mheTypeId=`: Full utilization, driver workload balance, demand patterns, dispatch efficiency, route variance, recommendations, and data quality audit.
- `GET /api/v1/admin/analytics/forecast?historyDays=30&horizonHours=24`: Gated demand forecast + holdout MAE/RMSE comparison.
- `POST /api/v1/admin/analytics/dispatch-advisories/apply`: Admin-approved dispatch radius/interval adjustment with audit log.
