using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase5RoutingAndTrackingEnhancements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "consecutive_deviation_count",
                table: "tracking_sessions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_deviation_confirmed_at",
                table: "tracking_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_deviation_event_at",
                table: "tracking_sessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "algorithm_identifier",
                table: "routes",
                type: "character varying(48)",
                maxLength: 48,
                nullable: false,
                defaultValue: "ASTAR_HAVERSINE_V1");

            migrationBuilder.AddColumn<Guid>(
                name: "destination_node_id",
                table: "routes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "route_status",
                table: "routes",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "VALID");

            migrationBuilder.AddColumn<Guid>(
                name: "start_node_id",
                table: "routes",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "consecutive_deviation_count",
                table: "tracking_sessions");

            migrationBuilder.DropColumn(
                name: "last_deviation_confirmed_at",
                table: "tracking_sessions");

            migrationBuilder.DropColumn(
                name: "last_deviation_event_at",
                table: "tracking_sessions");

            migrationBuilder.DropColumn(
                name: "algorithm_identifier",
                table: "routes");

            migrationBuilder.DropColumn(
                name: "destination_node_id",
                table: "routes");

            migrationBuilder.DropColumn(
                name: "route_status",
                table: "routes");

            migrationBuilder.DropColumn(
                name: "start_node_id",
                table: "routes");
        }
    }
}
