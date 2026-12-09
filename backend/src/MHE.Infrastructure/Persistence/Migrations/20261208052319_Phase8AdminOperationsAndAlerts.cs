using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase8AdminOperationsAndAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "admin_role",
                table: "provisioned_contexts",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "operational_alerts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    driver_id = table.Column<Guid>(type: "uuid", nullable: true),
                    mhe_asset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    edge_id = table.Column<Guid>(type: "uuid", nullable: true),
                    alert_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    deduplication_key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    occurrence_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    acknowledged_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    acknowledged_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    assigned_operator = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    assigned_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    resolution_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    resolved_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    first_occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_operational_alerts", x => x.id);
                    table.ForeignKey(
                        name: "FK_operational_alerts_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_operational_alerts_drivers_driver_id",
                        column: x => x.driver_id,
                        principalTable: "drivers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_operational_alerts_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_operational_alerts_driver_id",
                table: "operational_alerts",
                column: "driver_id");

            migrationBuilder.CreateIndex(
                name: "IX_operational_alerts_factory_id_booking_id",
                table: "operational_alerts",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_operational_alerts_factory_id_deduplication_key",
                table: "operational_alerts",
                columns: new[] { "factory_id", "deduplication_key" },
                filter: "status <> 'RESOLVED'");

            migrationBuilder.CreateIndex(
                name: "IX_operational_alerts_factory_id_status_severity_last_occurred~",
                table: "operational_alerts",
                columns: new[] { "factory_id", "status", "severity", "last_occurred_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "operational_alerts");

            migrationBuilder.DropColumn(
                name: "admin_role",
                table: "provisioned_contexts");
        }
    }
}
