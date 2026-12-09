using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase10EnterpriseIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "external_identity_mappings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    external_subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    external_email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    display_name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    external_role = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    mapped_context_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    mapped_admin_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    mapped_driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    department_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    badge_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_authenticated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_identity_mappings", x => x.id);
                    table.ForeignKey(
                        name: "FK_external_identity_mappings_drivers_mapped_driver_id",
                        column: x => x.mapped_driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_external_identity_mappings_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "integration_checkpoints",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    domain = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider_name = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    last_successful_sync_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_cursor = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_checkpoints", x => x.id);
                    table.ForeignKey(
                        name: "FK_integration_checkpoints_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "integration_dead_letters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: true),
                    domain = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    operation_name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    error_message = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    max_retries = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    next_retry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_dead_letters", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "integration_sync_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    domain = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    provider_name = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    provider_mode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    sync_mode = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    records_fetched = table.Column<int>(type: "integer", nullable: false),
                    records_applied = table.Column<int>(type: "integer", nullable: false),
                    records_skipped_conflict = table.Column<int>(type: "integer", nullable: false),
                    records_failed = table.Column<int>(type: "integer", nullable: false),
                    watermark_before_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    watermark_after_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    summary_json = table.Column<string>(type: "jsonb", nullable: true),
                    error_message = table.Column<string>(type: "character varying(1500)", maxLength: 1500, nullable: true),
                    triggered_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_integration_sync_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_integration_sync_runs_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "notification_delivery_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    channel = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    provider_name = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    template_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    recipient_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    subject = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    body_preview = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    error_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delivered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_delivery_logs", x => x.id);
                    table.ForeignKey(
                        name: "FK_notification_delivery_logs_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_external_identity_mappings_factory_id_provider_name_externa~",
                table: "external_identity_mappings",
                columns: new[] { "factory_id", "provider_name", "external_subject" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_identity_mappings_mapped_driver_id",
                table: "external_identity_mappings",
                column: "mapped_driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_integration_checkpoints_factory_id_domain",
                table: "integration_checkpoints",
                columns: new[] { "factory_id", "domain" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_dead_letters_factory_id_domain_created_at",
                table: "integration_dead_letters",
                columns: new[] { "factory_id", "domain", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_integration_dead_letters_status_next_retry_at",
                table: "integration_dead_letters",
                columns: new[] { "status", "next_retry_at" });

            migrationBuilder.CreateIndex(
                name: "IX_integration_sync_runs_factory_id_domain_idempotency_key",
                table: "integration_sync_runs",
                columns: new[] { "factory_id", "domain", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_integration_sync_runs_factory_id_domain_started_at",
                table: "integration_sync_runs",
                columns: new[] { "factory_id", "domain", "started_at" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_delivery_logs_factory_id_created_at",
                table: "notification_delivery_logs",
                columns: new[] { "factory_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_notification_delivery_logs_factory_id_idempotency_key_chann~",
                table: "notification_delivery_logs",
                columns: new[] { "factory_id", "idempotency_key", "channel" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_identity_mappings");

            migrationBuilder.DropTable(
                name: "integration_checkpoints");

            migrationBuilder.DropTable(
                name: "integration_dead_letters");

            migrationBuilder.DropTable(
                name: "integration_sync_runs");

            migrationBuilder.DropTable(
                name: "notification_delivery_logs");
        }
    }
}
