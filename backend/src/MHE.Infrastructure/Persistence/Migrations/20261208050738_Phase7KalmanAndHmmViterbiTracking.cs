using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase7KalmanAndHmmViterbiTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "kalman_velocity_x_mps",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "kalman_velocity_y_mps",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "map_match_confidence",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "matched_latitude",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "matched_longitude",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "pipeline_latency_ms",
                table: "driver_locations",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "processing_mode",
                table: "driver_locations",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "RAW");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "kalman_velocity_x_mps",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "kalman_velocity_y_mps",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "map_match_confidence",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "matched_latitude",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "matched_longitude",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "pipeline_latency_ms",
                table: "driver_locations");

            migrationBuilder.DropColumn(
                name: "processing_mode",
                table: "driver_locations");
        }
    }
}
