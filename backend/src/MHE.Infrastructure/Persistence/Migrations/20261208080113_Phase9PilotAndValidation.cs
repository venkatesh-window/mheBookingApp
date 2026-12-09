using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase9PilotAndValidation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_pilot",
                table: "factories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "pilot_feedbacks",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    factory_id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: true),
                    booking_reference = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    severity = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    reporter_actor_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    environment_label = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    resolution_notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    reviewed_by = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pilot_feedbacks", x => x.id);
                    table.ForeignKey(
                        name: "FK_pilot_feedbacks_bookings_factory_id_booking_id",
                        columns: x => new { x.factory_id, x.booking_id },
                        principalTable: "bookings",
                        principalColumns: new[] { "factory_id", "id" },
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_pilot_feedbacks_factories_factory_id",
                        column: x => x.factory_id,
                        principalTable: "factories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pilot_feedbacks_factory_id_booking_id",
                table: "pilot_feedbacks",
                columns: new[] { "factory_id", "booking_id" });

            migrationBuilder.CreateIndex(
                name: "IX_pilot_feedbacks_factory_id_status_created_at",
                table: "pilot_feedbacks",
                columns: new[] { "factory_id", "status", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pilot_feedbacks");

            migrationBuilder.DropColumn(
                name: "is_pilot",
                table: "factories");
        }
    }
}
