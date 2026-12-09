using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence.Configurations;

public sealed class FactoryConfiguration : IEntityTypeConfiguration<Factory>
{
    public void Configure(EntityTypeBuilder<Factory> b)
    {
        b.ToTable("factories", t => t.HasCheckConstraint("ck_factories_geofence", "geofence_radius_meters > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.Timezone).HasColumnName("timezone").HasMaxLength(64).IsRequired();
        b.Property(x => x.CenterLatitude).HasColumnName("center_latitude");
        b.Property(x => x.CenterLongitude).HasColumnName("center_longitude");
        b.Property(x => x.GeofenceRadiusMeters).HasColumnName("geofence_radius_meters");
        b.Property(x => x.GeofencePolygonGeoJson).HasColumnName("geofence_polygon_geojson").HasColumnType("jsonb");
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.IsPilot).HasColumnName("is_pilot").HasDefaultValue(false);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => x.Code).IsUnique();
    }
}

public sealed class FactoryDispatchConfigConfiguration : IEntityTypeConfiguration<FactoryDispatchConfig>
{
    public void Configure(EntityTypeBuilder<FactoryDispatchConfig> b)
    {
        b.ToTable("factory_dispatch_configs", t =>
        {
            t.HasCheckConstraint("ck_fdc_radii", "initial_radius_meters > 0 AND radius_increment_meters > 0 AND expansion_interval_seconds > 0 AND max_radius_meters >= initial_radius_meters");
            t.HasCheckConstraint("ck_fdc_otp", "otp_ttl_seconds BETWEEN 30 AND 1800 AND otp_max_attempts BETWEEN 1 AND 10 AND otp_resend_cooldown_seconds BETWEEN 5 AND 600 AND otp_lockout_seconds BETWEEN 30 AND 3600");
            t.HasCheckConstraint("ck_fdc_geofence", "pickup_geofence_radius_meters > 0 AND delivery_geofence_radius_meters > 0 AND arrival_max_gps_accuracy_meters > 0 AND arrival_max_gps_age_seconds > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.InitialRadiusMeters).HasColumnName("initial_radius_meters");
        b.Property(x => x.RadiusIncrementMeters).HasColumnName("radius_increment_meters");
        b.Property(x => x.ExpansionIntervalSeconds).HasColumnName("expansion_interval_seconds");
        b.Property(x => x.MaxRadiusMeters).HasColumnName("max_radius_meters");
        b.Property(x => x.ScheduledReleaseLeadMinutes).HasColumnName("scheduled_release_lead_minutes");
        b.Property(x => x.ScheduledBookingGraceMinutes).HasColumnName("scheduled_booking_grace_minutes");
        b.Property(x => x.OtpTtlSeconds).HasColumnName("otp_ttl_seconds");
        b.Property(x => x.OtpMaxAttempts).HasColumnName("otp_max_attempts");
        b.Property(x => x.OtpResendCooldownSeconds).HasColumnName("otp_resend_cooldown_seconds").HasDefaultValue(30);
        b.Property(x => x.OtpLockoutSeconds).HasColumnName("otp_lockout_seconds").HasDefaultValue(300);
        b.Property(x => x.PickupGeofenceRadiusMeters).HasColumnName("pickup_geofence_radius_meters").HasDefaultValue(35.0);
        b.Property(x => x.DeliveryGeofenceRadiusMeters).HasColumnName("delivery_geofence_radius_meters").HasDefaultValue(35.0);
        b.Property(x => x.ArrivalMaxGpsAccuracyMeters).HasColumnName("arrival_max_gps_accuracy_meters").HasDefaultValue(30.0);
        b.Property(x => x.ArrivalMaxGpsAgeSeconds).HasColumnName("arrival_max_gps_age_seconds").HasDefaultValue(30.0);
        b.Property(x => x.DelayThresholdSeconds).HasColumnName("delay_threshold_seconds");
        b.Property(x => x.RouteDeviationThresholdMeters).HasColumnName("route_deviation_threshold_meters");
        b.Property(x => x.RouteDeviationConsecutivePoints).HasColumnName("route_deviation_consecutive_points");
        b.Property(x => x.StaleLocationThresholdSeconds).HasColumnName("stale_location_threshold_seconds");
        b.Property(x => x.DriverHeartbeatTtlSeconds).HasColumnName("driver_heartbeat_ttl_seconds");
        b.Property(x => x.ReNotifyAfterRejection).HasColumnName("re_notify_after_rejection");
        b.Property(x => x.RequireEmployeeDeliveryConfirmation).HasColumnName("require_employee_delivery_confirmation");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => x.FactoryId).IsUnique();
        b.HasOne(x => x.Factory).WithOne(f => f.DispatchConfig).HasForeignKey<FactoryDispatchConfig>(x => x.FactoryId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProvisionedContextConfiguration : IEntityTypeConfiguration<ProvisionedContext>
{
    public void Configure(EntityTypeBuilder<ProvisionedContext> b)
    {
        b.ToTable("provisioned_contexts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.ContextType).HasColumnName("context_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<ContextType>());
        b.Property(x => x.AdminRole).HasColumnName("admin_role").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<AdminRole>());
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.DeviceOrStationCode).HasColumnName("device_or_station_code").HasMaxLength(128).IsRequired();
        b.Property(x => x.TokenKeyId).HasColumnName("token_key_id").HasMaxLength(64).IsRequired();
        b.Property(x => x.TokenHash).HasColumnName("token_hash").HasMaxLength(128).IsRequired();
        b.Property(x => x.IsRevoked).HasColumnName("is_revoked");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.DriverId, x.ContextType });
        b.HasOne(x => x.Factory).WithMany(f => f.ProvisionedContexts).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Driver).WithMany(d => d.ProvisionedContexts).HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DataImportJobConfiguration : IEntityTypeConfiguration<DataImportJob>
{
    public void Configure(EntityTypeBuilder<DataImportJob> b)
    {
        b.ToTable("data_import_jobs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DatasetType).HasColumnName("dataset_type").HasMaxLength(64).HasConversion(new SnakeUpperEnumConverter<ImportDatasetType>());
        b.Property(x => x.Format).HasColumnName("format").HasMaxLength(16).HasConversion(new SnakeUpperEnumConverter<ImportFormat>());
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<ImportJobStatus>());
        b.Property(x => x.TotalRows).HasColumnName("total_rows");
        b.Property(x => x.AcceptedRows).HasColumnName("accepted_rows");
        b.Property(x => x.RejectedRows).HasColumnName("rejected_rows");
        b.Property(x => x.ErrorSummaryJson).HasColumnName("error_summary_json").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");

        b.HasIndex(x => new { x.FactoryId, x.CreatedAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FactoryLocationConfiguration : IEntityTypeConfiguration<FactoryLocation>
{
    public void Configure(EntityTypeBuilder<FactoryLocation> b)
    {
        b.ToTable("factory_locations", t => t.HasCheckConstraint("ck_fl_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200).IsRequired();
        b.Property(x => x.LocationType).HasColumnName("location_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<LocationType>());
        b.Property(x => x.ZoneName).HasColumnName("zone_name").HasMaxLength(120);
        b.Property(x => x.Latitude).HasColumnName("latitude");
        b.Property(x => x.Longitude).HasColumnName("longitude");
        b.Property(x => x.LocalX).HasColumnName("local_x");
        b.Property(x => x.LocalY).HasColumnName("local_y");
        b.Property(x => x.IsPickupAllowed).HasColumnName("is_pickup_allowed");
        b.Property(x => x.IsDropAllowed).HasColumnName("is_drop_allowed");
        b.Property(x => x.IsActive).HasColumnName("is_active");

        b.HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.IsActive });
        b.HasOne(x => x.Factory).WithMany(f => f.Locations).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FactoryRoadNodeConfiguration : IEntityTypeConfiguration<FactoryRoadNode>
{
    public void Configure(EntityTypeBuilder<FactoryRoadNode> b)
    {
        b.ToTable("factory_road_nodes", t => t.HasCheckConstraint("ck_frn_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.NodeCode).HasColumnName("node_code").HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(200);
        b.Property(x => x.NodeType).HasColumnName("node_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<RoadNodeType>());
        b.Property(x => x.Latitude).HasColumnName("latitude");
        b.Property(x => x.Longitude).HasColumnName("longitude");
        b.Property(x => x.LocalX).HasColumnName("local_x");
        b.Property(x => x.LocalY).HasColumnName("local_y");
        b.Property(x => x.IsRestrictedZone).HasColumnName("is_restricted_zone");
        b.Property(x => x.IsActive).HasColumnName("is_active");

        b.HasIndex(x => new { x.FactoryId, x.NodeCode }).IsUnique();
        b.HasOne(x => x.Factory).WithMany(f => f.RoadNodes).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class FactoryRoadEdgeConfiguration : IEntityTypeConfiguration<FactoryRoadEdge>
{
    public void Configure(EntityTypeBuilder<FactoryRoadEdge> b)
    {
        b.ToTable("factory_road_edges", t =>
        {
            t.HasCheckConstraint("ck_fre_metrics", "distance_meters > 0 AND speed_limit_mps > 0 AND start_node_id <> end_node_id");
        });
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.StartNodeId).HasColumnName("start_node_id");
        b.Property(x => x.EndNodeId).HasColumnName("end_node_id");
        b.Property(x => x.EdgeCode).HasColumnName("edge_code").HasMaxLength(64).IsRequired();
        b.Property(x => x.DistanceMeters).HasColumnName("distance_meters");
        b.Property(x => x.RoadType).HasColumnName("road_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<RoadType>());
        b.Property(x => x.IsOneWay).HasColumnName("is_one_way");
        b.Property(x => x.RoadStatus).HasColumnName("road_status").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<RoadStatus>());
        b.Property(x => x.IsRestrictedZone).HasColumnName("is_restricted_zone");
        b.Property(x => x.AllowedMheTypeCodesJson).HasColumnName("allowed_mhe_type_codes").HasColumnType("jsonb");
        b.Property(x => x.MaxWeightKg).HasColumnName("max_weight_kg");
        b.Property(x => x.MaxHeightMeters).HasColumnName("max_height_meters");
        b.Property(x => x.MaxWidthMeters).HasColumnName("max_width_meters");
        b.Property(x => x.SpeedLimitMps).HasColumnName("speed_limit_mps");

        b.HasIndex(x => new { x.FactoryId, x.EdgeCode }).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.StartNodeId, x.RoadStatus });

        b.HasOne(x => x.Factory).WithMany(f => f.RoadEdges).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.StartNode)
            .WithMany(n => n.OutgoingEdges)
            .HasForeignKey(x => new { x.FactoryId, x.StartNodeId })
            .HasPrincipalKey(n => new { n.FactoryId, n.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.EndNode)
            .WithMany(n => n.IncomingEdges)
            .HasForeignKey(x => new { x.FactoryId, x.EndNodeId })
            .HasPrincipalKey(n => new { n.FactoryId, n.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class MheTypeConfiguration : IEntityTypeConfiguration<MheType>
{
    public void Configure(EntityTypeBuilder<MheType> b)
    {
        b.ToTable("mhe_types", t => t.HasCheckConstraint("ck_mt_cap", "min_capacity_kg > 0 AND max_capacity_kg >= min_capacity_kg AND default_speed_mps > 0"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        b.Property(x => x.Name).HasColumnName("name").HasMaxLength(160).IsRequired();
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(500);
        b.Property(x => x.MinCapacityKg).HasColumnName("min_capacity_kg").HasPrecision(10, 2);
        b.Property(x => x.MaxCapacityKg).HasColumnName("max_capacity_kg").HasPrecision(10, 2);
        b.Property(x => x.DefaultSpeedMps).HasColumnName("default_speed_mps");
        b.Property(x => x.IconKey).HasColumnName("icon_key").HasMaxLength(64);
        b.Property(x => x.SpecsJson).HasColumnName("specs_json").HasColumnType("jsonb");
        b.Property(x => x.IsActive).HasColumnName("is_active");

        b.HasIndex(x => new { x.FactoryId, x.Code }).IsUnique();
        b.HasOne(x => x.Factory).WithMany(f => f.MheTypes).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class MheAssetConfiguration : IEntityTypeConfiguration<MheAsset>
{
    public void Configure(EntityTypeBuilder<MheAsset> b)
    {
        b.ToTable("mhe_assets", t =>
        {
            t.HasCheckConstraint("ck_ma_capacity", "capacity_kg > 0");
            t.HasCheckConstraint("ck_ma_op_avail", "operational_status = 'OPERATIONAL' OR availability_status = 'UNAVAILABLE'");
        });
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.MheTypeId).HasColumnName("mhe_type_id");
        b.Property(x => x.AssetNumber).HasColumnName("asset_number").HasMaxLength(64).IsRequired();
        b.Property(x => x.CapacityKg).HasColumnName("capacity_kg").HasPrecision(10, 2);
        b.Property(x => x.OperationalStatus).HasColumnName("operational_status").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<MheOperationalStatus>());
        b.Property(x => x.AvailabilityStatus).HasColumnName("availability_status").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<MheAvailabilityStatus>());
        b.Property(x => x.CurrentBookingId).HasColumnName("current_booking_id");
        b.Property(x => x.HomeLocationId).HasColumnName("home_location_id");
        b.Property(x => x.LastLatitude).HasColumnName("last_latitude");
        b.Property(x => x.LastLongitude).HasColumnName("last_longitude");
        b.Property(x => x.AttributesJson).HasColumnName("attributes_json").HasColumnType("jsonb");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => x.AssetNumber).IsUnique();
        b.HasIndex(x => x.CurrentBookingId).IsUnique().HasFilter("current_booking_id IS NOT NULL");
        b.HasIndex(x => new { x.FactoryId, x.MheTypeId, x.OperationalStatus, x.AvailabilityStatus });

        b.HasOne(x => x.Factory).WithMany(f => f.MheAssets).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MheType)
            .WithMany(t => t.Assets)
            .HasForeignKey(x => new { x.FactoryId, x.MheTypeId })
            .HasPrincipalKey(t => new { t.FactoryId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.HomeLocation)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.HomeLocationId })
            .HasPrincipalKey(l => new { l.FactoryId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
