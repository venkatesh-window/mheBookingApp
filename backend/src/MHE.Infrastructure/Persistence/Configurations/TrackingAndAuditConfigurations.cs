using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence.Configurations;

public sealed class TrackingSessionConfiguration : IEntityTypeConfiguration<TrackingSession>
{
    public void Configure(EntityTypeBuilder<TrackingSession> b)
    {
        b.ToTable("tracking_sessions");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.SessionStatus).HasColumnName("session_status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<TrackingSessionStatus>());
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.EndedAt).HasColumnName("ended_at");
        b.Property(x => x.LastPingAt).HasColumnName("last_ping_at");
        b.Property(x => x.IsStale).HasColumnName("is_stale");
        b.Property(x => x.ConsecutiveDeviationCount).HasColumnName("consecutive_deviation_count").HasDefaultValue(0);
        b.Property(x => x.LastDeviationEventAt).HasColumnName("last_deviation_event_at");
        b.Property(x => x.LastDeviationConfirmedAt).HasColumnName("last_deviation_confirmed_at");

        b.HasIndex(x => new { x.BookingId, x.SessionStatus });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.TrackingSessions)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DriverLocationConfiguration : IEntityTypeConfiguration<DriverLocation>
{
    public void Configure(EntityTypeBuilder<DriverLocation> b)
    {
        b.ToTable("driver_locations", t => t.HasCheckConstraint("ck_dl_coords", "raw_latitude BETWEEN -90 AND 90 AND raw_longitude BETWEEN -180 AND 180"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.TrackingSessionId).HasColumnName("tracking_session_id");
        b.Property(x => x.ClientPointId).HasColumnName("client_point_id");
        b.Property(x => x.RawLatitude).HasColumnName("raw_latitude");
        b.Property(x => x.RawLongitude).HasColumnName("raw_longitude");
        b.Property(x => x.FilteredLatitude).HasColumnName("filtered_latitude");
        b.Property(x => x.FilteredLongitude).HasColumnName("filtered_longitude");
        b.Property(x => x.MatchedLatitude).HasColumnName("matched_latitude");
        b.Property(x => x.MatchedLongitude).HasColumnName("matched_longitude");
        b.Property(x => x.MatchedEdgeId).HasColumnName("matched_edge_id");
        b.Property(x => x.KalmanVelocityXMps).HasColumnName("kalman_velocity_x_mps");
        b.Property(x => x.KalmanVelocityYMps).HasColumnName("kalman_velocity_y_mps");
        b.Property(x => x.MapMatchConfidence).HasColumnName("map_match_confidence");
        b.Property(x => x.ProcessingMode).HasColumnName("processing_mode").HasMaxLength(32).HasDefaultValue("RAW").IsRequired();
        b.Property(x => x.PipelineLatencyMs).HasColumnName("pipeline_latency_ms");
        b.Property(x => x.AccuracyMeters).HasColumnName("accuracy_meters");
        b.Property(x => x.SpeedMps).HasColumnName("speed_mps");
        b.Property(x => x.HeadingDeg).HasColumnName("heading_deg");
        b.Property(x => x.IsOfflineSynced).HasColumnName("is_offline_synced");
        b.Property(x => x.ClientTimestampUtc).HasColumnName("client_timestamp_utc");
        b.Property(x => x.ReceivedAtUtc).HasColumnName("received_at_utc");

        b.HasIndex(x => x.ClientPointId).IsUnique().HasFilter("client_point_id IS NOT NULL");
        b.HasIndex(x => new { x.BookingId, x.ClientTimestampUtc });
        b.HasIndex(x => new { x.FactoryId, x.DriverId, x.ClientTimestampUtc });

        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TrackingSession)
            .WithMany(s => s.Locations)
            .HasForeignKey(x => new { x.FactoryId, x.TrackingSessionId })
            .HasPrincipalKey(s => new { s.FactoryId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MatchedEdge)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.MatchedEdgeId })
            .HasPrincipalKey(e => new { e.FactoryId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class RouteConfiguration : IEntityTypeConfiguration<Route>
{
    public void Configure(EntityTypeBuilder<Route> b)
    {
        b.ToTable("routes");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.LegType).HasColumnName("leg_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<RouteLegType>());
        b.Property(x => x.RouteVersion).HasColumnName("route_version");
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.StartNodeId).HasColumnName("start_node_id");
        b.Property(x => x.DestinationNodeId).HasColumnName("destination_node_id");
        b.Property(x => x.NodeIdsJson).HasColumnName("node_ids_json").HasColumnType("jsonb");
        b.Property(x => x.EdgeIdsJson).HasColumnName("edge_ids_json").HasColumnType("jsonb");
        b.Property(x => x.PolylineGeoJson).HasColumnName("polyline_geojson").HasColumnType("jsonb");
        b.Property(x => x.TotalDistanceMeters).HasColumnName("total_distance_meters");
        b.Property(x => x.EstimatedDurationSeconds).HasColumnName("estimated_duration_seconds");
        b.Property(x => x.AlgorithmIdentifier).HasColumnName("algorithm_identifier").HasMaxLength(48).HasDefaultValue("ASTAR_HAVERSINE_V1").IsRequired();
        b.Property(x => x.RouteStatus).HasColumnName("route_status").HasMaxLength(32).HasDefaultValue("VALID").IsRequired();
        b.Property(x => x.CalculatedAt).HasColumnName("calculated_at");

        b.HasIndex(x => new { x.BookingId, x.IsActive });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.Routes)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DeliveryOtpConfiguration : IEntityTypeConfiguration<DeliveryOtp>
{
    public void Configure(EntityTypeBuilder<DeliveryOtp> b)
    {
        b.ToTable("delivery_otps");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.OtpSalt).HasColumnName("otp_salt").HasMaxLength(128).IsRequired();
        b.Property(x => x.OtpHash).HasColumnName("otp_hash").HasMaxLength(128).IsRequired();
        b.Property(x => x.GenerationSequence).HasColumnName("generation_sequence").HasDefaultValue(1);
        b.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        b.Property(x => x.MaxAttempts).HasColumnName("max_attempts");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        b.Property(x => x.CooldownUntil).HasColumnName("cooldown_until");
        b.Property(x => x.ConsumedAt).HasColumnName("consumed_at");
        b.Property(x => x.SupersededAt).HasColumnName("superseded_at");
        b.Property(x => x.IsLocked).HasColumnName("is_locked");
        b.Property(x => x.LockedUntil).HasColumnName("locked_until");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => new { x.BookingId, x.CreatedAt });
        b.HasIndex(x => x.BookingId).HasFilter("consumed_at IS NULL AND superseded_at IS NULL");
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.DeliveryOtps)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DeliveryVerificationConfiguration : IEntityTypeConfiguration<DeliveryVerification>
{
    public void Configure(EntityTypeBuilder<DeliveryVerification> b)
    {
        b.ToTable("delivery_verifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.VerificationStage).HasColumnName("verification_stage").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<VerificationStage>());
        b.Property(x => x.VerifiedByDriverId).HasColumnName("verified_by_driver_id");
        b.Property(x => x.ConfirmedByActor).HasColumnName("confirmed_by_actor").HasMaxLength(128).IsRequired();
        b.Property(x => x.Latitude).HasColumnName("latitude");
        b.Property(x => x.Longitude).HasColumnName("longitude");
        b.Property(x => x.VerifiedAt).HasColumnName("verified_at");

        b.HasIndex(x => new { x.BookingId, x.VerificationStage }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.DeliveryVerifications)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.VerifiedByDriver).WithMany().HasForeignKey(x => x.VerifiedByDriverId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DelayReportConfiguration : IEntityTypeConfiguration<DelayReport>
{
    public void Configure(EntityTypeBuilder<DelayReport> b)
    {
        b.ToTable("delay_reports");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.SourceType).HasColumnName("source_type").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<DelayReportSource>());
        b.Property(x => x.ReporterActorId).HasColumnName("reporter_actor_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.Category).HasColumnName("category").HasMaxLength(36).HasConversion(new SnakeUpperEnumConverter<DelayReportCategory>());
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(1000).IsRequired();
        b.Property(x => x.ExpectedEtaSeconds).HasColumnName("expected_eta_seconds");
        b.Property(x => x.ActualDelaySeconds).HasColumnName("actual_delay_seconds");
        b.Property(x => x.DispatcherNotified).HasColumnName("dispatcher_notified");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => new { x.FactoryId, x.BookingId, x.CreatedAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.DelayReports)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class RouteDeviationEventConfiguration : IEntityTypeConfiguration<RouteDeviationEvent>
{
    public void Configure(EntityTypeBuilder<RouteDeviationEvent> b)
    {
        b.ToTable("route_deviation_events");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<RouteDeviationEventType>());
        b.Property(x => x.DeviationDistanceMeters).HasColumnName("deviation_distance_meters");
        b.Property(x => x.Latitude).HasColumnName("latitude");
        b.Property(x => x.Longitude).HasColumnName("longitude");
        b.Property(x => x.MatchedEdgeId).HasColumnName("matched_edge_id");
        b.Property(x => x.DispatcherNotified).HasColumnName("dispatcher_notified");
        b.Property(x => x.DetectedAt).HasColumnName("detected_at");

        b.HasIndex(x => new { x.FactoryId, x.BookingId, x.DetectedAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.RouteDeviationEvents)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MatchedEdge)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.MatchedEdgeId })
            .HasPrincipalKey(e => new { e.FactoryId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.TargetChannel).HasColumnName("target_channel").HasMaxLength(64).IsRequired();
        b.Property(x => x.TargetRecipientId).HasColumnName("target_recipient_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.EventName).HasColumnName("event_name").HasMaxLength(64).IsRequired();
        b.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb");
        b.Property(x => x.IsDelivered).HasColumnName("is_delivered");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.DeliveredAt).HasColumnName("delivered_at");

        b.HasIndex(x => new { x.FactoryId, x.BookingId, x.CreatedAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.ActorType).HasColumnName("actor_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<ActorType>());
        b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.Action).HasColumnName("action").HasMaxLength(96).IsRequired();
        b.Property(x => x.EntityType).HasColumnName("entity_type").HasMaxLength(64).IsRequired();
        b.Property(x => x.EntityId).HasColumnName("entity_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.Outcome).HasColumnName("outcome").HasMaxLength(32).IsRequired();
        b.Property(x => x.MetadataJson).HasColumnName("metadata_json").HasColumnType("jsonb");
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128);
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");

        b.HasIndex(x => new { x.FactoryId, x.OccurredAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.ToTable("idempotency_records");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(128).IsRequired();
        b.Property(x => x.OperationName).HasColumnName("operation_name").HasMaxLength(96).IsRequired();
        b.Property(x => x.RequestHash).HasColumnName("request_hash").HasMaxLength(128).IsRequired();
        b.Property(x => x.ResponseStatusCode).HasColumnName("response_status_code");
        b.Property(x => x.ResponseBodyJson).HasColumnName("response_body_json").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");

        b.HasIndex(x => new { x.FactoryId, x.OperationName, x.IdempotencyKey }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
