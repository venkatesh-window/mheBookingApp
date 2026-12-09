using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MHE.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Phase6PickupOtpAndDeliveryVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_fdc_otp",
                table: "factory_dispatch_configs");

            migrationBuilder.AddColumn<double>(
                name: "arrival_max_gps_accuracy_meters",
                table: "factory_dispatch_configs",
                type: "double precision",
                nullable: false,
                defaultValue: 30.0);

            migrationBuilder.AddColumn<double>(
                name: "arrival_max_gps_age_seconds",
                table: "factory_dispatch_configs",
                type: "double precision",
                nullable: false,
                defaultValue: 30.0);

            migrationBuilder.AddColumn<double>(
                name: "delivery_geofence_radius_meters",
                table: "factory_dispatch_configs",
                type: "double precision",
                nullable: false,
                defaultValue: 35.0);

            migrationBuilder.AddColumn<int>(
                name: "otp_lockout_seconds",
                table: "factory_dispatch_configs",
                type: "integer",
                nullable: false,
                defaultValue: 300);

            migrationBuilder.AddColumn<int>(
                name: "otp_resend_cooldown_seconds",
                table: "factory_dispatch_configs",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<double>(
                name: "pickup_geofence_radius_meters",
                table: "factory_dispatch_configs",
                type: "double precision",
                nullable: false,
                defaultValue: 35.0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "cooldown_until",
                table: "delivery_otps",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "driver_id",
                table: "delivery_otps",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "generation_sequence",
                table: "delivery_otps",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "locked_until",
                table: "delivery_otps",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "delivery_otps",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "arrived_at_destination_at",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "arrived_at_pickup_at",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "delivery_confirmed_at",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "driver_delivery_submitted_at",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_fdc_geofence",
                table: "factory_dispatch_configs",
                sql: "pickup_geofence_radius_meters > 0 AND delivery_geofence_radius_meters > 0 AND arrival_max_gps_accuracy_meters > 0 AND arrival_max_gps_age_seconds > 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fdc_otp",
                table: "factory_dispatch_configs",
                sql: "otp_ttl_seconds BETWEEN 30 AND 1800 AND otp_max_attempts BETWEEN 1 AND 10 AND otp_resend_cooldown_seconds BETWEEN 5 AND 600 AND otp_lockout_seconds BETWEEN 30 AND 3600");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_otps_booking_id",
                table: "delivery_otps",
                column: "booking_id",
                filter: "consumed_at IS NULL AND superseded_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_otps_driver_id",
                table: "delivery_otps",
                column: "driver_id");

            migrationBuilder.AddForeignKey(
                name: "FK_delivery_otps_drivers_driver_id",
                table: "delivery_otps",
                column: "driver_id",
                principalTable: "drivers",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_delivery_otps_drivers_driver_id",
                table: "delivery_otps");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fdc_geofence",
                table: "factory_dispatch_configs");

            migrationBuilder.DropCheckConstraint(
                name: "ck_fdc_otp",
                table: "factory_dispatch_configs");

            migrationBuilder.DropIndex(
                name: "IX_delivery_otps_booking_id",
                table: "delivery_otps");

            migrationBuilder.DropIndex(
                name: "IX_delivery_otps_driver_id",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "arrival_max_gps_accuracy_meters",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "arrival_max_gps_age_seconds",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "delivery_geofence_radius_meters",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "otp_lockout_seconds",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "otp_resend_cooldown_seconds",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "pickup_geofence_radius_meters",
                table: "factory_dispatch_configs");

            migrationBuilder.DropColumn(
                name: "cooldown_until",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "driver_id",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "generation_sequence",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "locked_until",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "delivery_otps");

            migrationBuilder.DropColumn(
                name: "arrived_at_destination_at",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "arrived_at_pickup_at",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "delivery_confirmed_at",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "driver_delivery_submitted_at",
                table: "bookings");

            migrationBuilder.AddCheckConstraint(
                name: "ck_fdc_otp",
                table: "factory_dispatch_configs",
                sql: "otp_ttl_seconds BETWEEN 30 AND 1800 AND otp_max_attempts BETWEEN 1 AND 10");
        }
    }
}
