# Database Design & Entity-Relationship Diagram (PostgreSQL)

## 1. Design Principles

1. **UUID Primary Keys** (`uuid` / `gen_random_uuid()`) across all tables to prevent sequential ID enumeration and simplify distributed/offline idempotency.
2. **Strict Multi-Factory Ownership**: Every factory-scoped entity carries `factory_id` (UUID FK -> `factories.id`) with composite unique constraints `(factory_id, id)` where cross-table child references must prove matching factory ownership!
3. **Timestamps with Timezone**: All temporal columns use PostgreSQL `timestamptz` stored in UTC.
4. **Geospatial Precision & Indexing**: Coordinates use `double precision` (`latitude`, `longitude`, WGS84 EPSG:4326) paired with optional `geography(Point, 4326)` PostGIS columns (`GiST` indexed) and local plant coordinates (`local_x`, `local_y` meters) for CAD/floor-plan alignment.
5. **Concurrency & Anti-Double-Allocation Guards**: Enforced directly in PostgreSQL via partial unique indexes and check constraints — never left solely to application memory.

---

## 2. Complete ER Diagram

```mermaid
erDiagram
    FACTORIES ||--|| FACTORY_DISPATCH_CONFIGS : configures
    FACTORIES ||--o{ PROVISIONED_CONTEXTS : authorizes
    FACTORIES ||--o{ DATA_IMPORT_JOBS : audits
    FACTORIES ||--o{ FACTORY_LOCATIONS : contains
    FACTORIES ||--o{ FACTORY_ROAD_NODES : owns
    FACTORIES ||--o{ FACTORY_ROAD_EDGES : owns
    FACTORY_ROAD_NODES ||--o{ FACTORY_ROAD_EDGES : starts_edge
    FACTORY_ROAD_NODES ||--o{ FACTORY_ROAD_EDGES : ends_edge

    FACTORIES ||--o{ MHE_TYPES : supports
    FACTORIES ||--o{ MHE_ASSETS : owns
    MHE_TYPES ||--o{ MHE_ASSETS : categorizes

    DRIVERS ||--o{ DRIVER_FACTORY_ASSIGNMENTS : assigned_to
    FACTORIES ||--o{ DRIVER_FACTORY_ASSIGNMENTS : rosters
    DRIVERS ||--|| DRIVER_AVAILABILITY : has_live_state
    MHE_ASSETS ||--o{ DRIVER_AVAILABILITY : checked_out_to
    DRIVERS ||--o{ DRIVER_QUALIFICATIONS : certified_for
    MHE_TYPES ||--o{ DRIVER_QUALIFICATIONS : qualifies

    FACTORIES ||--o{ BOOKINGS : scopes
    MHE_TYPES ||--o{ BOOKINGS : requests_type
    MHE_ASSETS ||--o{ BOOKINGS : allocates
    DRIVERS ||--o{ BOOKINGS : accepts
    BOOKINGS ||--o{ BOOKING_LOCATIONS : defines_endpoints
    FACTORY_LOCATIONS ||--o{ BOOKING_LOCATIONS : referenced_station
    BOOKINGS ||--o{ BOOKING_ASSIGNMENTS : assigns
    DRIVERS ||--o{ BOOKING_ASSIGNMENTS : fulfills
    MHE_ASSETS ||--o{ BOOKING_ASSIGNMENTS : utilizes
    BOOKINGS ||--o{ BOOKING_STATUS_HISTORY : logs_transitions
    BOOKINGS ||--o{ BOOKING_DRIVER_NOTIFICATIONS : dispatches_offer
    DRIVERS ||--o{ BOOKING_DRIVER_NOTIFICATIONS : receives_offer

    BOOKINGS ||--o{ TRACKING_SESSIONS : opens_session
    DRIVERS ||--o{ TRACKING_SESSIONS : streams_session
    TRACKING_SESSIONS ||--o{ DRIVER_LOCATIONS : records_telemetry
    DRIVERS ||--o{ DRIVER_LOCATIONS : reports_gps
    BOOKINGS ||--o{ ROUTES : calculates_paths

    BOOKINGS ||--o{ DELIVERY_OTPS : issues_pickup_otp
    BOOKINGS ||--o{ DELIVERY_VERIFICATIONS : records_verifications
    BOOKINGS ||--o{ DELAY_REPORTS : captures_delays
    BOOKINGS ||--o{ ROUTE_DEVIATION_EVENTS : captures_deviations
    FACTORIES ||--o{ NOTIFICATIONS : dispatches_alerts
    BOOKINGS ||--o{ NOTIFICATIONS : relates_to
    FACTORIES ||--o{ AUDIT_LOGS : records_audit
    FACTORIES ||--o{ IDEMPOTENCY_RECORDS : deduplicates
    FACTORIES ||--o{ OPERATIONAL_ALERTS : raises_alerts
    BOOKINGS ||--o{ OPERATIONAL_ALERTS : triggers_alert

    FACTORIES {
        uuid id PK
        varchar code UK
        varchar name
        varchar timezone
        double center_latitude
        double center_longitude
        double geofence_radius_meters
        jsonb geofence_polygon_geojson
        boolean is_active
        timestamptz created_at
    }

    FACTORY_DISPATCH_CONFIGS {
        uuid id PK
        uuid factory_id FK
        int initial_radius_meters
        int radius_increment_meters
        int expansion_interval_seconds
        int max_radius_meters
        int scheduled_release_lead_minutes
        int otp_ttl_seconds
        int otp_max_attempts
        double delay_threshold_seconds
        double route_deviation_threshold_meters
        int route_deviation_consecutive_points
        double stale_location_threshold_seconds
        int otp_resend_cooldown_seconds
        int otp_lockout_seconds
        double pickup_geofence_radius_meters
        double delivery_geofence_radius_meters
        double arrival_max_gps_accuracy_meters
        double arrival_max_gps_age_seconds
        boolean require_employee_delivery_confirmation
        timestamptz updated_at
    }

    PROVISIONED_CONTEXTS {
        uuid id PK
        uuid factory_id FK
        varchar context_type
        varchar admin_role
        uuid driver_id FK
        varchar device_or_station_code
        varchar token_key_id
        varchar token_hash UK
        boolean is_revoked
        timestamptz expires_at
        timestamptz created_at
    }

    FACTORY_LOCATIONS {
        uuid id PK
        uuid factory_id FK
        varchar code
        varchar name
        varchar location_type
        varchar zone_name
        double latitude
        double longitude
        double local_x
        double local_y
        boolean is_pickup_allowed
        boolean is_drop_allowed
        boolean is_active
    }

    FACTORY_ROAD_NODES {
        uuid id PK
        uuid factory_id FK
        varchar node_code
        varchar name
        varchar node_type
        double latitude
        double longitude
        double local_x
        double local_y
        boolean is_restricted_zone
        boolean is_active
    }

    FACTORY_ROAD_EDGES {
        uuid id PK
        uuid factory_id FK
        uuid start_node_id FK
        uuid end_node_id FK
        varchar edge_code
        double distance_meters
        varchar road_type
        boolean is_one_way
        varchar road_status
        boolean is_restricted_zone
        jsonb allowed_mhe_type_codes
        double max_weight_kg
        double max_height_meters
        double max_width_meters
        double speed_limit_mps
    }

    MHE_TYPES {
        uuid id PK
        uuid factory_id FK
        varchar code
        varchar name
        varchar description
        double min_capacity_kg
        double max_capacity_kg
        double default_speed_mps
        varchar icon_key
        jsonb specs_json
        boolean is_active
    }

    MHE_ASSETS {
        uuid id PK
        uuid factory_id FK
        uuid mhe_type_id FK
        varchar asset_number UK
        double capacity_kg
        varchar operational_status
        varchar availability_status
        uuid current_booking_id
        uuid home_location_id FK
        double last_latitude
        double last_longitude
        jsonb attributes_json
        timestamptz updated_at
    }

    DRIVERS {
        uuid id PK
        varchar driver_code UK
        varchar display_name
        varchar badge_number
        boolean is_active
        timestamptz created_at
    }

    DRIVER_FACTORY_ASSIGNMENTS {
        uuid id PK
        uuid driver_id FK
        uuid factory_id FK
        boolean is_primary
        boolean is_active
        timestamptz assigned_at
    }

    DRIVER_AVAILABILITY {
        uuid id PK
        uuid driver_id FK
        uuid factory_id FK
        varchar status
        boolean is_online
        uuid current_mhe_asset_id FK
        uuid current_booking_id
        double current_latitude
        double current_longitude
        timestamptz last_location_at
        timestamptz last_heartbeat_at
        timestamptz updated_at
    }

    DRIVER_QUALIFICATIONS {
        uuid id PK
        uuid driver_id FK
        uuid factory_id FK
        uuid mhe_type_id FK
        varchar certification_code
        timestamptz valid_from
        timestamptz valid_until
        boolean is_active
    }

    BOOKINGS {
        uuid id PK
        varchar booking_reference UK
        uuid factory_id FK
        uuid mhe_type_id FK
        uuid allocated_mhe_asset_id FK
        uuid assigned_driver_id FK
        uuid provisioned_context_id FK
        varchar requested_station_label
        varchar booking_type
        varchar status
        boolean is_scheduled
        timestamptz scheduled_start_at
        int estimated_duration_minutes
        timestamptz scheduled_release_at
        int dispatch_attempt_number
        int current_search_radius_meters
        timestamptz dispatch_started_at
        timestamptz next_radius_expansion_at
        timestamptz accepted_at
        timestamptz arrived_at_pickup_at
        timestamptz pickup_verified_at
        timestamptz arrived_at_destination_at
        timestamptz driver_delivery_submitted_at
        timestamptz delivery_confirmed_at
        timestamptz completed_at
        timestamptz created_at
        timestamptz updated_at
    }

    BOOKING_LOCATIONS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        varchar role
        uuid factory_location_id FK
        varchar label
        double latitude
        double longitude
        uuid snapped_node_id FK
    }

    BOOKING_ASSIGNMENTS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        uuid driver_id FK
        uuid mhe_asset_id FK
        varchar assignment_status
        timestamptz assigned_at
        timestamptz released_at
    }

    BOOKING_STATUS_HISTORY {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        varchar previous_status
        varchar new_status
        varchar actor_type
        varchar actor_id
        text reason
        timestamptz occurred_at
    }

    BOOKING_DRIVER_NOTIFICATIONS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        int dispatch_attempt_number
        uuid driver_id FK
        int notified_at_radius_meters
        double distance_meters
        varchar response_status
        timestamptz notified_at
        timestamptz responded_at
    }

    TRACKING_SESSIONS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        uuid driver_id FK
        varchar session_status
        timestamptz started_at
        timestamptz ended_at
        timestamptz last_ping_at
        boolean is_stale
    }

    DRIVER_LOCATIONS {
        uuid id PK
        uuid factory_id FK
        uuid driver_id FK
        uuid booking_id FK
        uuid tracking_session_id FK
        uuid client_point_id UK
        double raw_latitude
        double raw_longitude
        double filtered_latitude
        double filtered_longitude
        double matched_latitude
        double matched_longitude
        double kalman_velocity_x_mps
        double kalman_velocity_y_mps
        double map_match_confidence
        varchar processing_mode
        double pipeline_latency_ms
        uuid matched_edge_id FK
        double accuracy_meters
        double speed_mps
        double heading_deg
        boolean is_offline_synced
        timestamptz client_timestamp_utc
        timestamptz received_at_utc
    }

    ROUTES {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        uuid start_node_id FK
        uuid destination_node_id FK
        varchar leg_type
        varchar algorithm_identifier
        varchar route_status
        int route_version
        boolean is_active
        jsonb node_ids_json
        jsonb edge_ids_json
        jsonb polyline_geojson
        double total_distance_meters
        double estimated_duration_seconds
        timestamptz calculated_at
    }

    DELIVERY_OTPS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        uuid driver_id FK
        int generation_sequence
        varchar otp_salt
        varchar otp_hash
        int attempt_count
        int max_attempts
        timestamptz expires_at
        timestamptz cooldown_until
        timestamptz superseded_at
        timestamptz consumed_at
        boolean is_locked
        timestamptz locked_until
        timestamptz created_at
    }

    DELIVERY_VERIFICATIONS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        varchar verification_stage
        uuid verified_by_driver_id FK
        varchar confirmed_by_actor
        double latitude
        double longitude
        timestamptz verified_at
    }

    DELAY_REPORTS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        varchar source_type
        varchar reporter_actor_id
        varchar category
        text description
        double expected_eta_seconds
        double actual_delay_seconds
        boolean dispatcher_notified
        timestamptz created_at
    }

    ROUTE_DEVIATION_EVENTS {
        uuid id PK
        uuid booking_id FK
        uuid factory_id FK
        uuid driver_id FK
        varchar event_type
        double deviation_distance_meters
        double latitude
        double longitude
        uuid matched_edge_id FK
        boolean dispatcher_notified
        timestamptz detected_at
    }

    NOTIFICATIONS {
        uuid id PK
        uuid factory_id FK
        uuid booking_id FK
        varchar target_channel
        varchar target_recipient_id
        varchar event_name
        jsonb payload_json
        boolean is_delivered
        timestamptz created_at
        timestamptz delivered_at
    }

    AUDIT_LOGS {
        uuid id PK
        uuid factory_id FK
        varchar actor_type
        varchar actor_id
        varchar action
        varchar entity_type
        varchar entity_id
        varchar outcome
        jsonb metadata_json
        varchar correlation_id
        timestamptz occurred_at
    }

    IDEMPOTENCY_RECORDS {
        uuid id PK
        uuid factory_id FK
        varchar idempotency_key
        varchar operation_name
        varchar request_hash
        int response_status_code
        jsonb response_body_json
        timestamptz created_at
        timestamptz expires_at
    }

    DATA_IMPORT_JOBS {
        uuid id PK
        uuid factory_id FK
        varchar dataset_type
        varchar format
        varchar status
        int total_rows
        int accepted_rows
        int rejected_rows
        jsonb error_summary_json
        timestamptz created_at
        timestamptz completed_at
    }

    OPERATIONAL_ALERTS {
        uuid id PK
        uuid factory_id FK
        uuid booking_id FK
        uuid driver_id FK
        uuid mhe_asset_id FK
        uuid edge_id FK
        varchar alert_type
        varchar severity
        varchar status
        varchar deduplication_key
        varchar title
        varchar message
        jsonb metadata_json
        int occurrence_count
        varchar acknowledged_by
        timestamptz acknowledged_at
        varchar assigned_operator
        timestamptz assigned_at
        varchar resolution_notes
        varchar resolved_by
        timestamptz resolved_at
        timestamptz first_occurred_at
        timestamptz last_occurred_at
    }
```

---

## 3. Critical Constraints, Indexes & Integrity Guarantees

### 3.1 Composite Factory Ownership Keys
To prevent accidental cross-factory links even at the SQL layer:
- Parent tables (`factory_locations`, `factory_road_nodes`, `mhe_types`, `mhe_assets`, `bookings`, `drivers` via `driver_factory_assignments`) expose `UNIQUE (factory_id, id)`.
- Child tables (`booking_locations`, `booking_assignments`, `factory_road_edges`, `driver_qualifications`, `routes`) include `factory_id` and reference `(factory_id, parent_id)` via composite foreign keys.

### 3.2 Concurrency & Anti-Double-Allocation Partial Unique Indexes
```sql
-- 1. Only ONE active assignment per booking
CREATE UNIQUE INDEX uq_booking_assignments_active_booking
    ON booking_assignments (booking_id)
    WHERE assignment_status = 'ACTIVE';

-- 2. Only ONE active booking per MHE asset at any moment
CREATE UNIQUE INDEX uq_mhe_assets_current_booking
    ON mhe_assets (current_booking_id)
    WHERE current_booking_id IS NOT NULL;

-- 3. Only ONE active booking per driver availability record
CREATE UNIQUE INDEX uq_driver_availability_current_booking
    ON driver_availability (current_booking_id)
    WHERE current_booking_id IS NOT NULL;

-- 4. Never notify the same driver twice for the same booking dispatch attempt
CREATE UNIQUE INDEX uq_booking_driver_notifications_dedup
    ON booking_driver_notifications (booking_id, dispatch_attempt_number, driver_id);

-- 5. Idempotent client GPS point deduplication
CREATE UNIQUE INDEX uq_driver_locations_client_point
    ON driver_locations (client_point_id)
    WHERE client_point_id IS NOT NULL;

-- 6. Idempotency key scoped by factory + operation
CREATE UNIQUE INDEX uq_idempotency_factory_op_key
    ON idempotency_records (factory_id, operation_name, idempotency_key);
```

### 3.3 Check Constraints
- `factories`: `geofence_radius_meters > 0`
- `factory_dispatch_configs`: `initial_radius_meters > 0`, `radius_increment_meters > 0`, `expansion_interval_seconds > 0`, `max_radius_meters >= initial_radius_meters`, `otp_ttl_seconds BETWEEN 30 AND 1800`, `otp_max_attempts BETWEEN 1 AND 10`
- `mhe_types`: `min_capacity_kg > 0`, `max_capacity_kg >= min_capacity_kg`, `default_speed_mps > 0`
- `mhe_assets`: `capacity_kg > 0`, `operational_status IN ('OPERATIONAL', 'MAINTENANCE', 'OUT_OF_SERVICE', 'RETIRED')`, `availability_status IN ('AVAILABLE', 'ALLOCATED', 'IN_USE', 'UNAVAILABLE')`, plus `CHECK ((operational_status = 'OPERATIONAL') OR availability_status = 'UNAVAILABLE')` (prevents non-operational equipment from being marked available!)
- `factory_road_edges`: `distance_meters > 0`, `speed_limit_mps > 0`, `start_node_id <> end_node_id`, `road_status IN ('OPEN', 'CLOSED', 'MAINTENANCE', 'BLOCKED')`
- `booking_locations`: `latitude BETWEEN -90 AND 90`, `longitude BETWEEN -180 AND 180`, `role IN ('PICKUP', 'DROP')`, `UNIQUE (booking_id, role)`

### 3.4 Performance & Geospatial Indexes
- **Driver Discovery Hot Query Index**:
  - `CREATE INDEX ix_driver_availability_dispatch ON driver_availability (factory_id, status, is_online) WHERE status = 'AVAILABLE' AND is_online = true AND current_booking_id IS NULL;`
  - PostGIS spatial column `geo_point geography(Point, 4326)` with `CREATE INDEX ix_driver_availability_geo ON driver_availability USING GIST (geo_point);` (and numeric `(factory_id, current_latitude, current_longitude)` composite index for bounding-box pre-filter compatibility).
- **13-Second Dispatch Worker Poll Index**:
  - `CREATE INDEX ix_bookings_dispatch_due ON bookings (next_radius_expansion_at) WHERE status = 'SEARCHING_FOR_DRIVER';`
- **Scheduled Release Poll Index**:
  - `CREATE INDEX ix_bookings_scheduled_due ON bookings (scheduled_release_at) WHERE status = 'CREATED' AND is_scheduled = true;`
- **Scheduled Overlap Capacity Index**:
  - `CREATE INDEX ix_bookings_factory_type_schedule ON bookings (factory_id, mhe_type_id, scheduled_start_at) WHERE status IN ('CREATED', 'SEARCHING_FOR_DRIVER', 'ACCEPTED', 'EN_ROUTE_TO_PICKUP', 'ARRIVED_AT_PICKUP', 'OTP_PENDING', 'PICKUP_VERIFIED', 'EN_ROUTE_TO_DESTINATION', 'ARRIVED_AT_DESTINATION');`
- **Factory Location & Road Graph Indexes**:
  - `ix_factory_locations_factory_active (factory_id, is_active)`
  - `ix_road_nodes_factory (factory_id)` + spatial `GIST (geo_point)`
  - `ix_road_edges_factory_start (factory_id, start_node_id, road_status)`

---

## 4. Phases 9–10 Schema Extensions (`Phase9PilotAndValidation`, `Phase10EnterpriseIntegrations`)
- `factories.is_pilot` (`boolean`, default `false`)
- `pilot_feedbacks`: stores User Portal, Driver Portal, and Admin Portal UAT feedback linked via composite FK `(factory_id, booking_id)`.
- `external_identity_mappings`: unique per `(factory_id, provider_name, external_subject)` mapping enterprise OIDC subjects to context types, admin roles, and drivers.
- `integration_sync_runs`: records sync metadata, watermarks, applied/skipped-conflict/failed counts, and `(factory_id, domain, idempotency_key)` deduplication.
- `integration_checkpoints`: per-factory, per-domain incremental sync watermarks.
- `integration_dead_letters`: retryable failure store (`PENDING_RETRY`, `RETRIED_SUCCEEDED`, `EXHAUSTED`, `DISMISSED`).
- `notification_delivery_logs`: multi-channel notification audit trail (`IN_APP`, `EMAIL`, `SMS`, `ENTERPRISE_WEBHOOK`) deduplicated by `(factory_id, idempotency_key, channel)`.
