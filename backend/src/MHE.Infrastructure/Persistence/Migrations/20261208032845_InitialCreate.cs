using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "drivers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    badge_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_drivers", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "factories",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    center_latitude = table.Column<double>(type: "double precision", nullable: false),
                    center_longitude = table.Column<double>(type: "double precision", nullable: false),
                    geofence_radius_meters = table.Column<double>(type: "double precision", nullable: false),
                    geofence_polygon_geojson = table.Column<string>(type: "jsonb", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_factories", x => x.id);
                    table.CheckConstraint("ck_factories_geofence", "geofence_radius_meters > 0");
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    actor_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    action = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    entity_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_logs", x => x.id);
                    table.ForeignKey(
                        name: "FK_audit_logs_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "data_import_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dataset_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    format = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    total_rows = table.Column<int>(type: "integer", nullable: false),
                    accepted_rows = table.Column<int>(type: "integer", nullable: false),
                    rejected_rows = table.Column<int>(type: "integer", nullable: false),
                    error_summary_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_data_import_jobs", x => x.id);
                    table.ForeignKey(
                        name: "FK_data_import_jobs_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "driver_factory_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_primary = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_factory_assignments", x => x.id);
                    table.UniqueConstraint("AK_driver_factory_assignments_factory_id_driver_id", x => new { x.factory_id, x.driver_id });
                    table.ForeignKey(
                        name: "FK_driver_factory_assignments_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_factory_assignments_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "factory_dispatch_configs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    initial_radius_meters = table.Column<int>(type: "integer", nullable: false),
                    radius_increment_meters = table.Column<int>(type: "integer", nullable: false),
                    expansion_interval_seconds = table.Column<int>(type: "integer", nullable: false),
                    max_radius_meters = table.Column<int>(type: "integer", nullable: false),
                    scheduled_release_lead_minutes = table.Column<int>(type: "integer", nullable: false),
                    scheduled_booking_grace_minutes = table.Column<int>(type: "integer", nullable: false),
                    otp_ttl_seconds = table.Column<int>(type: "integer", nullable: false),
                    otp_max_attempts = table.Column<int>(type: "integer", nullable: false),
                    delay_threshold_seconds = table.Column<double>(type: "double precision", nullable: false),
                    route_deviation_threshold_meters = table.Column<double>(type: "double precision", nullable: false),
                    route_deviation_consecutive_points = table.Column<int>(type: "integer", nullable: false),
                    stale_location_threshold_seconds = table.Column<double>(type: "double precision", nullable: false),
                    driver_heartbeat_ttl_seconds = table.Column<double>(type: "double precision", nullable: false),
                    re_notify_after_rejection = table.Column<bool>(type: "boolean", nullable: false),
                    require_employee_delivery_confirmation = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_factory_dispatch_configs", x => x.id);
                    table.CheckConstraint("ck_fdc_otp", "otp_ttl_seconds BETWEEN 30 AND 1800 AND otp_max_attempts BETWEEN 1 AND 10");
                    table.CheckConstraint("ck_fdc_radii", "initial_radius_meters > 0 AND radius_increment_meters > 0 AND expansion_interval_seconds > 0 AND max_radius_meters >= initial_radius_meters");
                    table.ForeignKey(
                        name: "FK_factory_dispatch_configs_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "factory_locations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    location_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    zone_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: false),
                    longitude = table.Column<double>(type: "double precision", nullable: false),
                    local_x = table.Column<double>(type: "double precision", nullable: true),
                    local_y = table.Column<double>(type: "double precision", nullable: true),
                    is_pickup_allowed = table.Column<bool>(type: "boolean", nullable: false),
                    is_drop_allowed = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_factory_locations", x => x.id);
                    table.UniqueConstraint("AK_factory_locations_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_fl_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "FK_factory_locations_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "factory_road_nodes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    node_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    node_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: false),
                    longitude = table.Column<double>(type: "double precision", nullable: false),
                    local_x = table.Column<double>(type: "double precision", nullable: true),
                    local_y = table.Column<double>(type: "double precision", nullable: true),
                    is_restricted_zone = table.Column<bool>(type: "boolean", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_factory_road_nodes", x => x.id);
                    table.UniqueConstraint("AK_factory_road_nodes_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_frn_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "FK_factory_road_nodes_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "idempotency_records",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    operation_name = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    request_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    response_status_code = table.Column<int>(type: "integer", nullable: false),
                    response_body_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_idempotency_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_idempotency_records_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mhe_types",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    min_capacity_kg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    max_capacity_kg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    default_speed_mps = table.Column<double>(type: "double precision", nullable: false),
                    icon_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    specs_json = table.Column<string>(type: "jsonb", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mhe_types", x => x.id);
                    table.UniqueConstraint("AK_mhe_types_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_mt_cap", "min_capacity_kg > 0 AND max_capacity_kg >= min_capacity_kg AND default_speed_mps > 0");
                    table.ForeignKey(
                        name: "FK_mhe_types_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "provisioned_contexts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    context_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    device_or_station_code = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    token_key_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    token_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    is_revoked = table.Column<bool>(type: "boolean", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_provisioned_contexts", x => x.id);
                    table.ForeignKey(
                        name: "FK_provisioned_contexts_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_provisioned_contexts_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "factory_road_edges",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    end_node_id = table.Column<Guid>(type: "uuid", nullable: false),
                    edge_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    distance_meters = table.Column<double>(type: "double precision", nullable: false),
                    road_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_one_way = table.Column<bool>(type: "boolean", nullable: false),
                    road_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_restricted_zone = table.Column<bool>(type: "boolean", nullable: false),
                    allowed_mhe_type_codes = table.Column<string>(type: "jsonb", nullable: true),
                    max_weight_kg = table.Column<double>(type: "double precision", nullable: true),
                    max_height_meters = table.Column<double>(type: "double precision", nullable: true),
                    max_width_meters = table.Column<double>(type: "double precision", nullable: true),
                    speed_limit_mps = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_factory_road_edges", x => x.id);
                    table.UniqueConstraint("AK_factory_road_edges_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_fre_metrics", "distance_meters > 0 AND speed_limit_mps > 0 AND start_node_id <> end_node_id");
                    table.ForeignKey(
                        name: "FK_factory_road_edges_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_factory_road_edges_factory_road_nodes_factory_id_end_node_id",
                        columns: x => new { x.factory_id, x.end_node_id },
                        principalTable: "factory_road_nodes",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_factory_road_edges_factory_road_nodes_factory_id_start_node~",
                        columns: x => new { x.factory_id, x.start_node_id },
                        principalTable: "factory_road_nodes",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "driver_qualifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mhe_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    certification_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_qualifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_driver_qualifications_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_qualifications_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_qualifications_mhe_types_factory_id_mhe_type_id",
                        columns: x => new { x.factory_id, x.mhe_type_id },
                        principalTable: "mhe_types",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "mhe_assets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mhe_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    capacity_kg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: false),
                    operational_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    availability_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    current_booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    home_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    last_latitude = table.Column<double>(type: "double precision", nullable: true),
                    last_longitude = table.Column<double>(type: "double precision", nullable: true),
                    attributes_json = table.Column<string>(type: "jsonb", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_mhe_assets", x => x.id);
                    table.UniqueConstraint("AK_mhe_assets_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_ma_capacity", "capacity_kg > 0");
                    table.CheckConstraint("ck_ma_op_avail", "operational_status = 'OPERATIONAL' OR availability_status = 'UNAVAILABLE'");
                    table.ForeignKey(
                        name: "FK_mhe_assets_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_mhe_assets_factory_locations_factory_id_home_location_id",
                        columns: x => new { x.factory_id, x.home_location_id },
                        principalTable: "factory_locations",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_mhe_assets_mhe_types_factory_id_mhe_type_id",
                        columns: x => new { x.factory_id, x.mhe_type_id },
                        principalTable: "mhe_types",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "bookings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mhe_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    required_capacity_kg = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    allocated_mhe_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    assigned_driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provisioned_context_id = table.Column<Guid>(type: "uuid", nullable: true),
                    requested_station_label = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    booking_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    status = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    is_scheduled = table.Column<bool>(type: "boolean", nullable: false),
                    scheduled_start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    estimated_duration_minutes = table.Column<int>(type: "integer", nullable: false),
                    scheduled_release_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    dispatch_attempt_number = table.Column<int>(type: "integer", nullable: false),
                    current_search_radius_meters = table.Column<int>(type: "integer", nullable: false),
                    dispatch_started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    next_radius_expansion_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    pickup_verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bookings", x => x.id);
                    table.UniqueConstraint("AK_bookings_factory_id_id", x => new { x.factory_id, x.id });
                    table.CheckConstraint("ck_bookings_duration", "estimated_duration_minutes > 0");
                    table.ForeignKey(
                        name: "FK_bookings_drivers_assigned_driver_id",
                        column: x => x.assigned_driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bookings_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bookings_mhe_assets_factory_id_allocated_mhe_asset_id",
                        columns: x => new { x.factory_id, x.allocated_mhe_asset_id },
                        principalTable: "mhe_assets",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bookings_mhe_types_factory_id_mhe_type_id",
                        columns: x => new { x.factory_id, x.mhe_type_id },
                        principalTable: "mhe_types",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_bookings_provisioned_contexts_provisioned_context_id",
                        column: x => x.provisioned_context_id,
                        principalTable: "provisioned_contexts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "driver_availability",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_online = table.Column<bool>(type: "boolean", nullable: false),
                    current_mhe_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    current_booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    current_latitude = table.Column<double>(type: "double precision", nullable: true),
                    current_longitude = table.Column<double>(type: "double precision", nullable: true),
                    last_location_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_heartbeat_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_availability", x => x.id);
                    table.ForeignKey(
                        name: "FK_driver_availability_driver_factory_assignments_factory_id_d~",
                        columns: x => new { x.factory_id, x.driver_id },
                        principalTable: "driver_factory_assignments",
                        principalColumns: new[] { "factory_id", "driver_id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_availability_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_availability_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_availability_mhe_assets_factory_id_current_mhe_asset~",
                        columns: x => new { x.factory_id, x.current_mhe_asset_id },
                        principalTable: "mhe_assets",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "booking_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    mhe_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    assignment_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    released_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_assignments", x => x.id);
                    table.ForeignKey(
                        name: "FK_booking_assignments_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_assignments_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_assignments_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_assignments_mhe_assets_factory_id_mhe_asset_id",
                        columns: x => new { x.factory_id, x.mhe_asset_id },
                        principalTable: "mhe_assets",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "booking_driver_notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    dispatch_attempt_number = table.Column<int>(type: "integer", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notified_at_radius_meters = table.Column<int>(type: "integer", nullable: false),
                    distance_meters = table.Column<double>(type: "double precision", nullable: false),
                    response_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    rejection_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_driver_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_booking_driver_notifications_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_booking_driver_notifications_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_driver_notifications_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "booking_locations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    factory_location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: false),
                    longitude = table.Column<double>(type: "double precision", nullable: false),
                    snapped_node_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_locations", x => x.id);
                    table.CheckConstraint("ck_bl_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "FK_booking_locations_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_booking_locations_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_locations_factory_locations_factory_id_factory_loca~",
                        columns: x => new { x.factory_id, x.factory_location_id },
                        principalTable: "factory_locations",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_booking_locations_factory_road_nodes_factory_id_snapped_nod~",
                        columns: x => new { x.factory_id, x.snapped_node_id },
                        principalTable: "factory_road_nodes",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "booking_status_history",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    previous_status = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: true),
                    new_status = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    actor_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_booking_status_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_booking_status_history_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_booking_status_history_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delay_reports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    reporter_actor_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    category = table.Column<string>(type: "character varying(36)", maxLength: 36, nullable: false),
                    description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    expected_eta_seconds = table.Column<double>(type: "double precision", nullable: true),
                    actual_delay_seconds = table.Column<double>(type: "double precision", nullable: true),
                    dispatcher_notified = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delay_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_delay_reports_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delay_reports_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_otps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    otp_salt = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    otp_hash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_locked = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_otps", x => x.id);
                    table.ForeignKey(
                        name: "FK_delivery_otps_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delivery_otps_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "delivery_verifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    verification_stage = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    verified_by_driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmed_by_actor = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: true),
                    longitude = table.Column<double>(type: "double precision", nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_verifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_delivery_verifications_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_delivery_verifications_drivers_verified_by_driver_id",
                        column: x => x.verified_by_driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_delivery_verifications_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_channel = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    target_recipient_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    event_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    is_delivered = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_notifications_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_notifications_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "route_deviation_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    deviation_distance_meters = table.Column<double>(type: "double precision", nullable: false),
                    latitude = table.Column<double>(type: "double precision", nullable: false),
                    longitude = table.Column<double>(type: "double precision", nullable: false),
                    matched_edge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    dispatcher_notified = table.Column<bool>(type: "boolean", nullable: false),
                    detected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_route_deviation_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_route_deviation_events_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_route_deviation_events_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_route_deviation_events_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_route_deviation_events_factory_road_edges_factory_id_matche~",
                        columns: x => new { x.factory_id, x.matched_edge_id },
                        principalTable: "factory_road_edges",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "routes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    leg_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    route_version = table.Column<int>(type: "integer", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    node_ids_json = table.Column<string>(type: "jsonb", nullable: false),
                    edge_ids_json = table.Column<string>(type: "jsonb", nullable: false),
                    polyline_geojson = table.Column<string>(type: "jsonb", nullable: false),
                    total_distance_meters = table.Column<double>(type: "double precision", nullable: false),
                    estimated_duration_seconds = table.Column<double>(type: "double precision", nullable: false),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_routes", x => x.id);
                    table.ForeignKey(
                        name: "FK_routes_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_routes_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tracking_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_ping_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_stale = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tracking_sessions", x => x.id);
                    table.UniqueConstraint("AK_tracking_sessions_factory_id_id", x => new { x.factory_id, x.id });
                    table.ForeignKey(
                        name: "FK_tracking_sessions_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tracking_sessions_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_tracking_sessions_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "driver_locations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    tracking_session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    client_point_id = table.Column<Guid>(type: "uuid", nullable: true),
                    raw_latitude = table.Column<double>(type: "double precision", nullable: false),
                    raw_longitude = table.Column<double>(type: "double precision", nullable: false),
                    filtered_latitude = table.Column<double>(type: "double precision", nullable: true),
                    filtered_longitude = table.Column<double>(type: "double precision", nullable: true),
                    matched_edge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    accuracy_meters = table.Column<double>(type: "double precision", nullable: true),
                    speed_mps = table.Column<double>(type: "double precision", nullable: true),
                    heading_deg = table.Column<double>(type: "double precision", nullable: true),
                    is_offline_synced = table.Column<bool>(type: "boolean", nullable: false),
                    client_timestamp_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_driver_locations", x => x.id);
                    table.CheckConstraint("ck_dl_coords", "raw_latitude BETWEEN -90 AND 90 AND raw_longitude BETWEEN -180 AND 180");
                    table.ForeignKey(
                        name: "FK_driver_locations_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_locations_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_locations_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_locations_factory_road_edges_factory_id_matched_edge~",
                        columns: x => new { x.factory_id, x.matched_edge_id },
                        principalTable: "factory_road_edges",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_driver_locations_tracking_sessions_factory_id_tracking_sess~",
                        columns: x => new { x.factory_id, x.tracking_session_id },
                        principalTable: "tracking_sessions",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_factory_id_occurred_at",
                table: "audit_logs",
                columns: new[] { "factory_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_assignments_booking_id",
                table: "booking_assignments",
                column: "booking_id",
                unique: true,
                filter: "assignment_status = 'ACTIVE'");

            migrationBuilder.CreateIndex(
                name: "IX_booking_assignments_driver_id",
                table: "booking_assignments",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_assignments_factory_id_booking_id",
                table: "booking_assignments",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_assignments_factory_id_driver_id_assignment_status",
                table: "booking_assignments",
                columns: new[] { "factory_id", "driver_id", "assignment_status" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_assignments_factory_id_mhe_asset_id",
                table: "booking_assignments",
                columns: new[] { "factory_id", "mhe_asset_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_driver_notifications_booking_id_dispatch_attempt_nu~",
                table: "booking_driver_notifications",
                columns: new[] { "booking_id", "dispatch_attempt_number", "driver_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_booking_driver_notifications_driver_id",
                table: "booking_driver_notifications",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_booking_driver_notifications_factory_id_booking_id",
                table: "booking_driver_notifications",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_driver_notifications_factory_id_driver_id_response_~",
                table: "booking_driver_notifications",
                columns: new[] { "factory_id", "driver_id", "response_status" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_locations_booking_id_role",
                table: "booking_locations",
                columns: new[] { "booking_id", "role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_booking_locations_factory_id_booking_id",
                table: "booking_locations",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_locations_factory_id_factory_location_id",
                table: "booking_locations",
                columns: new[] { "factory_id", "factory_location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_locations_factory_id_snapped_node_id",
                table: "booking_locations",
                columns: new[] { "factory_id", "snapped_node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_status_history_booking_id_occurred_at",
                table: "booking_status_history",
                columns: new[] { "booking_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "IX_booking_status_history_factory_id_booking_id",
                table: "booking_status_history",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_assigned_driver_id",
                table: "bookings",
                column: "assigned_driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_bookings_booking_reference",
                table: "bookings",
                column: "booking_reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_bookings_factory_id_allocated_mhe_asset_id",
                table: "bookings",
                columns: new[] { "factory_id", "allocated_mhe_asset_id" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_factory_id_created_at",
                table: "bookings",
                columns: new[] { "factory_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_factory_id_mhe_type_id_scheduled_start_at",
                table: "bookings",
                columns: new[] { "factory_id", "mhe_type_id", "scheduled_start_at" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_next_radius_expansion_at",
                table: "bookings",
                column: "next_radius_expansion_at",
                filter: "status = 'SEARCHING_FOR_DRIVER'");

            migrationBuilder.CreateIndex(
                name: "IX_bookings_provisioned_context_id",
                table: "bookings",
                column: "provisioned_context_id");

            migrationBuilder.CreateIndex(
                name: "IX_bookings_scheduled_release_at",
                table: "bookings",
                column: "scheduled_release_at",
                filter: "status = 'CREATED' AND is_scheduled = true");

            migrationBuilder.CreateIndex(
                name: "IX_data_import_jobs_factory_id_created_at",
                table: "data_import_jobs",
                columns: new[] { "factory_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_delay_reports_factory_id_booking_id_created_at",
                table: "delay_reports",
                columns: new[] { "factory_id", "booking_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_otps_booking_id_created_at",
                table: "delivery_otps",
                columns: new[] { "booking_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_otps_factory_id_booking_id",
                table: "delivery_otps",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_verifications_booking_id_verification_stage",
                table: "delivery_verifications",
                columns: new[] { "booking_id", "verification_stage" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_delivery_verifications_factory_id_booking_id",
                table: "delivery_verifications",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_verifications_verified_by_driver_id",
                table: "delivery_verifications",
                column: "verified_by_driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_current_booking_id",
                table: "driver_availability",
                column: "current_booking_id",
                unique: true,
                filter: "current_booking_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_driver_id",
                table: "driver_availability",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_factory_id_current_latitude_current_lon~",
                table: "driver_availability",
                columns: new[] { "factory_id", "current_latitude", "current_longitude" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_factory_id_current_mhe_asset_id",
                table: "driver_availability",
                columns: new[] { "factory_id", "current_mhe_asset_id" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_factory_id_driver_id",
                table: "driver_availability",
                columns: new[] { "factory_id", "driver_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_driver_availability_factory_id_status_is_online",
                table: "driver_availability",
                columns: new[] { "factory_id", "status", "is_online" },
                filter: "status = 'AVAILABLE' AND is_online = true AND current_booking_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_driver_factory_assignments_driver_id",
                table: "driver_factory_assignments",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_factory_assignments_factory_id_driver_id",
                table: "driver_factory_assignments",
                columns: new[] { "factory_id", "driver_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_booking_id_client_timestamp_utc",
                table: "driver_locations",
                columns: new[] { "booking_id", "client_timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_client_point_id",
                table: "driver_locations",
                column: "client_point_id",
                unique: true,
                filter: "client_point_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_driver_id",
                table: "driver_locations",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_factory_id_booking_id",
                table: "driver_locations",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_factory_id_driver_id_client_timestamp_utc",
                table: "driver_locations",
                columns: new[] { "factory_id", "driver_id", "client_timestamp_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_factory_id_matched_edge_id",
                table: "driver_locations",
                columns: new[] { "factory_id", "matched_edge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_locations_factory_id_tracking_session_id",
                table: "driver_locations",
                columns: new[] { "factory_id", "tracking_session_id" });

            migrationBuilder.CreateIndex(
                name: "IX_driver_qualifications_driver_id_factory_id_mhe_type_id",
                table: "driver_qualifications",
                columns: new[] { "driver_id", "factory_id", "mhe_type_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_driver_qualifications_factory_id_mhe_type_id",
                table: "driver_qualifications",
                columns: new[] { "factory_id", "mhe_type_id" });

            migrationBuilder.CreateIndex(
                name: "IX_drivers_driver_code",
                table: "drivers",
                column: "driver_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_factories_code",
                table: "factories",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_factory_dispatch_configs_factory_id",
                table: "factory_dispatch_configs",
                column: "factory_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_factory_locations_factory_id_code",
                table: "factory_locations",
                columns: new[] { "factory_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_factory_locations_factory_id_is_active",
                table: "factory_locations",
                columns: new[] { "factory_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "IX_factory_road_edges_factory_id_edge_code",
                table: "factory_road_edges",
                columns: new[] { "factory_id", "edge_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_factory_road_edges_factory_id_end_node_id",
                table: "factory_road_edges",
                columns: new[] { "factory_id", "end_node_id" });

            migrationBuilder.CreateIndex(
                name: "IX_factory_road_edges_factory_id_start_node_id_road_status",
                table: "factory_road_edges",
                columns: new[] { "factory_id", "start_node_id", "road_status" });

            migrationBuilder.CreateIndex(
                name: "IX_factory_road_nodes_factory_id_node_code",
                table: "factory_road_nodes",
                columns: new[] { "factory_id", "node_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_idempotency_records_factory_id_operation_name_idempotency_k~",
                table: "idempotency_records",
                columns: new[] { "factory_id", "operation_name", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mhe_assets_asset_number",
                table: "mhe_assets",
                column: "asset_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_mhe_assets_current_booking_id",
                table: "mhe_assets",
                column: "current_booking_id",
                unique: true,
                filter: "current_booking_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_mhe_assets_factory_id_home_location_id",
                table: "mhe_assets",
                columns: new[] { "factory_id", "home_location_id" });

            migrationBuilder.CreateIndex(
                name: "IX_mhe_assets_factory_id_mhe_type_id_operational_status_availa~",
                table: "mhe_assets",
                columns: new[] { "factory_id", "mhe_type_id", "operational_status", "availability_status" });

            migrationBuilder.CreateIndex(
                name: "IX_mhe_types_factory_id_code",
                table: "mhe_types",
                columns: new[] { "factory_id", "code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_factory_id_booking_id_created_at",
                table: "notifications",
                columns: new[] { "factory_id", "booking_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_provisioned_contexts_driver_id",
                table: "provisioned_contexts",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_provisioned_contexts_factory_id_driver_id_context_type",
                table: "provisioned_contexts",
                columns: new[] { "factory_id", "driver_id", "context_type" });

            migrationBuilder.CreateIndex(
                name: "IX_provisioned_contexts_token_hash",
                table: "provisioned_contexts",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_route_deviation_events_driver_id",
                table: "route_deviation_events",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_route_deviation_events_factory_id_booking_id_detected_at",
                table: "route_deviation_events",
                columns: new[] { "factory_id", "booking_id", "detected_at" });

            migrationBuilder.CreateIndex(
                name: "IX_route_deviation_events_factory_id_matched_edge_id",
                table: "route_deviation_events",
                columns: new[] { "factory_id", "matched_edge_id" });

            migrationBuilder.CreateIndex(
                name: "IX_routes_booking_id_is_active",
                table: "routes",
                columns: new[] { "booking_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "IX_routes_factory_id_booking_id",
                table: "routes",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_tracking_sessions_booking_id_session_status",
                table: "tracking_sessions",
                columns: new[] { "booking_id", "session_status" });

            migrationBuilder.CreateIndex(
                name: "IX_tracking_sessions_driver_id",
                table: "tracking_sessions",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_tracking_sessions_factory_id_booking_id",
                table: "tracking_sessions",
                columns: new[] { "factory_id", "booking_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "booking_assignments");

            migrationBuilder.DropTable(
                name: "booking_driver_notifications");

            migrationBuilder.DropTable(
                name: "booking_locations");

            migrationBuilder.DropTable(
                name: "booking_status_history");

            migrationBuilder.DropTable(
                name: "data_import_jobs");

            migrationBuilder.DropTable(
                name: "delay_reports");

            migrationBuilder.DropTable(
                name: "delivery_otps");

            migrationBuilder.DropTable(
                name: "delivery_verifications");

            migrationBuilder.DropTable(
                name: "driver_availability");

            migrationBuilder.DropTable(
                name: "driver_locations");

            migrationBuilder.DropTable(
                name: "driver_qualifications");

            migrationBuilder.DropTable(
                name: "factory_dispatch_configs");

            migrationBuilder.DropTable(
                name: "idempotency_records");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "route_deviation_events");

            migrationBuilder.DropTable(
                name: "routes");

            migrationBuilder.DropTable(
                name: "driver_factory_assignments");

            migrationBuilder.DropTable(
                name: "tracking_sessions");

            migrationBuilder.DropTable(
                name: "factory_road_edges");

            migrationBuilder.DropTable(
                name: "bookings");

            migrationBuilder.DropTable(
                name: "factory_road_nodes");

            migrationBuilder.DropTable(
                name: "mhe_assets");

            migrationBuilder.DropTable(
                name: "provisioned_contexts");

            migrationBuilder.DropTable(
                name: "factory_locations");

            migrationBuilder.DropTable(
                name: "mhe_types");

            migrationBuilder.DropTable(
                name: "drivers");

            migrationBuilder.DropTable(
                name: "factories");
        }
    }
}
