# ADMIN & OPERATIONS PORTAL GUIDE

**Application**: `admin-portal/` (Default Port `4202`)  
**Access Model**: Role-scoped provisioned `FACTORY_ADMIN` token or `X-Admin-Bootstrap-Key` (Bootstrap / Super Admin setup). Backed strictly by backend RBAC (`AdminAccessGuard`).

## Role Matrix
- **`SUPER_ADMIN`**: Full multi-factory creation/updates, all operations, imports, provisioning, integrations, advisories, analytics.
- **`FACTORY_ADMIN`**: Full management scoped strictly to the authorized factory.
- **`DISPATCH_OPERATOR`**: Live dashboard/map, alert Acknowledge/Assign/Resolve, road edge status (`OPEN`/`CLOSED`/`MAINTENANCE`/`BLOCKED`), dispatch policy & advisories, analytics & dead-letter replay.
- **`FLEET_MANAGER`**: MHE types, MHE assets, driver roster/certifications, factory locations, road nodes/edges, and dataset validation audits.
- **`READ_ONLY_AUDITOR`**: View dashboards, live operations map, alerts, dataset validation, analytics/intelligence/forecasts, sync runs, audit logs, and CSV exports (all mutating operations blocked `403`).

## Portal Workflows
1. **Dashboard**: Real-time 24h KPIs, fleet utilization, driver availability, open alert severity badges, and system health probe metrics.
2. **Live Operations**: Interactive Leaflet factory map plotting bays/docks, road aisles (colored by Open/Closed/Restricted status), live MHE positions, active trips, and SignalR live updates.
3. **Alerts & Pilot Feedback**:
   - **Operational Alerts**: Acknowledge, assign, or resolve `ROUTE_DEVIATION`, `TRIP_DELAY`, `OTP_LOCKOUT`, `NO_DRIVER_FOUND`, `MAINTENANCE_BLOCK`, and `ROAD_BLOCKED`.
   - **Pilot Feedback**: Filter and review requestor/driver yard feedback (`OPEN` -> `IN_REVIEW` -> `RESOLVED`).
4. **Fleet & Network**:
   - Manage MHE Types, MHE Assets (`OPERATIONAL`/`MAINTENANCE`/`OUT_OF_SERVICE`/`RETIRED`), Drivers, Qualifications, Locations, and Road Graph.
   - Run **Validate Road Network** and **Full Dataset Readiness Audit** (`GET /api/v1/admin/validation/dataset-report`) before onboarding a plant.
5. **Reports & Intelligence (`Phase 8 + Phase 11`)**:
   - **Executive Summary & CSV Export**: Asset utilization table and CSV download.
   - **Optimization Intelligence**: Filter by MHE category and date window to view interval-merged time-state breakdown, Driver Workload Balance CV, Hourly Demand bars, Data Quality GPS/booking exclusions, explainable optimization recommendations, and admin-approved dispatch advisories.
   - **Demand Forecast & Backtest**: Displays gated historical demand forecast and holdout MAE/RMSE against naive baseline (`INSUFFICIENT_HISTORICAL_DATA` until >= 7 active days and >= 14 hourly buckets exist).
6. **Settings (`Phase 8 + Phase 10`)**:
   - **Dispatch Policy & Tokens**: Edit factory dispatch radii, OTP security, geofences, and issue/revoke `ProvisionedContext` tokens.
   - **Enterprise OIDC & Integrations**: Inspect OIDC mapping rules, preview external claims, trigger incremental/full sync runs, replay dead-letter queue failures, and view outbound notification logs.
7. **Audit Logs**: Query immutable factory audit records by action, actor type, outcome, and date range.
