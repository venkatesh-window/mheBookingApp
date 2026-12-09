using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence.Configurations;

public sealed class DriverConfiguration : IEntityTypeConfiguration<Driver>
{
    public void Configure(EntityTypeBuilder<Driver> b)
    {
        b.ToTable("drivers");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.DriverCode).HasColumnName("driver_code").HasMaxLength(64).IsRequired();
        b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(160).IsRequired();
        b.Property(x => x.BadgeNumber).HasColumnName("badge_number").HasMaxLength(64).IsRequired();
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => x.DriverCode).IsUnique();
    }
}

public sealed class DriverFactoryAssignmentConfiguration : IEntityTypeConfiguration<DriverFactoryAssignment>
{
    public void Configure(EntityTypeBuilder<DriverFactoryAssignment> b)
    {
        b.ToTable("driver_factory_assignments");
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.DriverId });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.IsPrimary).HasColumnName("is_primary");
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.AssignedAt).HasColumnName("assigned_at");

        b.HasIndex(x => new { x.FactoryId, x.DriverId }).IsUnique();
        b.HasOne(x => x.Driver).WithMany(d => d.FactoryAssignments).HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Factory).WithMany(f => f.DriverAssignments).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DriverAvailabilityConfiguration : IEntityTypeConfiguration<DriverAvailability>
{
    public void Configure(EntityTypeBuilder<DriverAvailability> b)
    {
        b.ToTable("driver_availability");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<DriverAvailabilityStatus>());
        b.Property(x => x.IsOnline).HasColumnName("is_online");
        b.Property(x => x.CurrentMheAssetId).HasColumnName("current_mhe_asset_id");
        b.Property(x => x.CurrentBookingId).HasColumnName("current_booking_id");
        b.Property(x => x.CurrentLatitude).HasColumnName("current_latitude");
        b.Property(x => x.CurrentLongitude).HasColumnName("current_longitude");
        b.Property(x => x.LastLocationAt).HasColumnName("last_location_at");
        b.Property(x => x.LastHeartbeatAt).HasColumnName("last_heartbeat_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => new { x.FactoryId, x.DriverId }).IsUnique();
        b.HasIndex(x => x.CurrentBookingId).IsUnique().HasFilter("current_booking_id IS NOT NULL");
        b.HasIndex(x => new { x.FactoryId, x.Status, x.IsOnline })
            .HasFilter("status = 'AVAILABLE' AND is_online = true AND current_booking_id IS NULL");
        b.HasIndex(x => new { x.FactoryId, x.CurrentLatitude, x.CurrentLongitude });

        b.HasOne(x => x.Driver).WithMany(d => d.Availabilities).HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<DriverFactoryAssignment>()
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.DriverId })
            .HasPrincipalKey(a => new { a.FactoryId, a.DriverId })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.CurrentMheAsset)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.CurrentMheAssetId })
            .HasPrincipalKey(a => new { a.FactoryId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DriverQualificationConfiguration : IEntityTypeConfiguration<DriverQualification>
{
    public void Configure(EntityTypeBuilder<DriverQualification> b)
    {
        b.ToTable("driver_qualifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.MheTypeId).HasColumnName("mhe_type_id");
        b.Property(x => x.CertificationCode).HasColumnName("certification_code").HasMaxLength(64).IsRequired();
        b.Property(x => x.ValidFrom).HasColumnName("valid_from");
        b.Property(x => x.ValidUntil).HasColumnName("valid_until");
        b.Property(x => x.IsActive).HasColumnName("is_active");

        b.HasIndex(x => new { x.DriverId, x.FactoryId, x.MheTypeId }).IsUnique();
        b.HasOne(x => x.Driver).WithMany(d => d.Qualifications).HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MheType)
            .WithMany(m => m.DriverQualifications)
            .HasForeignKey(x => new { x.FactoryId, x.MheTypeId })
            .HasPrincipalKey(m => new { m.FactoryId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BookingConfiguration : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.ToTable("bookings", t => t.HasCheckConstraint("ck_bookings_duration", "estimated_duration_minutes > 0"));
        b.HasKey(x => x.Id);
        b.HasAlternateKey(x => new { x.FactoryId, x.Id });

        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingReference).HasColumnName("booking_reference").HasMaxLength(64).IsRequired();
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.MheTypeId).HasColumnName("mhe_type_id");
        b.Property(x => x.RequiredCapacityKg).HasColumnName("required_capacity_kg").HasPrecision(10, 2);
        b.Property(x => x.AllocatedMheAssetId).HasColumnName("allocated_mhe_asset_id");
        b.Property(x => x.AssignedDriverId).HasColumnName("assigned_driver_id");
        b.Property(x => x.ProvisionedContextId).HasColumnName("provisioned_context_id");
        b.Property(x => x.RequestedStationLabel).HasColumnName("requested_station_label").HasMaxLength(128).IsRequired();
        b.Property(x => x.BookingType).HasColumnName("booking_type").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<BookingType>());
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(36).HasConversion(new SnakeUpperEnumConverter<BookingStatus>());
        b.Property(x => x.IsScheduled).HasColumnName("is_scheduled");
        b.Property(x => x.ScheduledStartAt).HasColumnName("scheduled_start_at");
        b.Property(x => x.EstimatedDurationMinutes).HasColumnName("estimated_duration_minutes");
        b.Property(x => x.ScheduledReleaseAt).HasColumnName("scheduled_release_at");
        b.Property(x => x.DispatchAttemptNumber).HasColumnName("dispatch_attempt_number");
        b.Property(x => x.CurrentSearchRadiusMeters).HasColumnName("current_search_radius_meters");
        b.Property(x => x.DispatchStartedAt).HasColumnName("dispatch_started_at");
        b.Property(x => x.NextRadiusExpansionAt).HasColumnName("next_radius_expansion_at");
        b.Property(x => x.AcceptedAt).HasColumnName("accepted_at");
        b.Property(x => x.ArrivedAtPickupAt).HasColumnName("arrived_at_pickup_at");
        b.Property(x => x.PickupVerifiedAt).HasColumnName("pickup_verified_at");
        b.Property(x => x.ArrivedAtDestinationAt).HasColumnName("arrived_at_destination_at");
        b.Property(x => x.DriverDeliverySubmittedAt).HasColumnName("driver_delivery_submitted_at");
        b.Property(x => x.DeliveryConfirmedAt).HasColumnName("delivery_confirmed_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.Notes).HasColumnName("notes").HasMaxLength(500);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => x.BookingReference).IsUnique();
        b.HasIndex(x => x.NextRadiusExpansionAt).HasFilter("status = 'SEARCHING_FOR_DRIVER'");
        b.HasIndex(x => x.ScheduledReleaseAt).HasFilter("status = 'CREATED' AND is_scheduled = true");
        b.HasIndex(x => new { x.FactoryId, x.MheTypeId, x.ScheduledStartAt });
        b.HasIndex(x => new { x.FactoryId, x.CreatedAt });

        b.HasOne(x => x.Factory).WithMany(f => f.Bookings).HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MheType)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.MheTypeId })
            .HasPrincipalKey(m => new { m.FactoryId, m.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AllocatedMheAsset)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.AllocatedMheAssetId })
            .HasPrincipalKey(a => new { a.FactoryId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AssignedDriver).WithMany().HasForeignKey(x => x.AssignedDriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ProvisionedContext).WithMany().HasForeignKey(x => x.ProvisionedContextId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BookingLocationConfiguration : IEntityTypeConfiguration<BookingLocation>
{
    public void Configure(EntityTypeBuilder<BookingLocation> b)
    {
        b.ToTable("booking_locations", t => t.HasCheckConstraint("ck_bl_coords", "latitude BETWEEN -90 AND 90 AND longitude BETWEEN -180 AND 180"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Role).HasColumnName("role").HasMaxLength(16).HasConversion(new SnakeUpperEnumConverter<BookingLocationRole>());
        b.Property(x => x.FactoryLocationId).HasColumnName("factory_location_id");
        b.Property(x => x.Label).HasColumnName("label").HasMaxLength(200).IsRequired();
        b.Property(x => x.Latitude).HasColumnName("latitude");
        b.Property(x => x.Longitude).HasColumnName("longitude");
        b.Property(x => x.SnappedNodeId).HasColumnName("snapped_node_id");

        b.HasIndex(x => new { x.BookingId, x.Role }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.Locations)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.FactoryLocation)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.FactoryLocationId })
            .HasPrincipalKey(l => new { l.FactoryId, l.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SnappedNode)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.SnappedNodeId })
            .HasPrincipalKey(n => new { n.FactoryId, n.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BookingAssignmentConfiguration : IEntityTypeConfiguration<BookingAssignment>
{
    public void Configure(EntityTypeBuilder<BookingAssignment> b)
    {
        b.ToTable("booking_assignments");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.MheAssetId).HasColumnName("mhe_asset_id");
        b.Property(x => x.AssignmentStatus).HasColumnName("assignment_status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<AssignmentStatus>());
        b.Property(x => x.AssignedAt).HasColumnName("assigned_at");
        b.Property(x => x.ReleasedAt).HasColumnName("released_at");

        b.HasIndex(x => x.BookingId).IsUnique().HasFilter("assignment_status = 'ACTIVE'");
        b.HasIndex(x => new { x.FactoryId, x.DriverId, x.AssignmentStatus });

        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.Assignments)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MheAsset)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.MheAssetId })
            .HasPrincipalKey(a => new { a.FactoryId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BookingStatusHistoryConfiguration : IEntityTypeConfiguration<BookingStatusHistory>
{
    public void Configure(EntityTypeBuilder<BookingStatusHistory> b)
    {
        b.ToTable("booking_status_history");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.PreviousStatus).HasColumnName("previous_status").HasMaxLength(36).HasConversion(new SnakeUpperEnumConverter<BookingStatus>());
        b.Property(x => x.NewStatus).HasColumnName("new_status").HasMaxLength(36).HasConversion(new SnakeUpperEnumConverter<BookingStatus>());
        b.Property(x => x.ActorType).HasColumnName("actor_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<ActorType>());
        b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(500);
        b.Property(x => x.OccurredAt).HasColumnName("occurred_at");

        b.HasIndex(x => new { x.BookingId, x.OccurredAt });
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.StatusHistory)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class BookingDriverNotificationConfiguration : IEntityTypeConfiguration<BookingDriverNotification>
{
    public void Configure(EntityTypeBuilder<BookingDriverNotification> b)
    {
        b.ToTable("booking_driver_notifications");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.DispatchAttemptNumber).HasColumnName("dispatch_attempt_number");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.NotifiedAtRadiusMeters).HasColumnName("notified_at_radius_meters");
        b.Property(x => x.DistanceMeters).HasColumnName("distance_meters");
        b.Property(x => x.ResponseStatus).HasColumnName("response_status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<DriverNotificationResponseStatus>());
        b.Property(x => x.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(300);
        b.Property(x => x.NotifiedAt).HasColumnName("notified_at");
        b.Property(x => x.RespondedAt).HasColumnName("responded_at");
        b.Property(x => x.ExpiresAt).HasColumnName("expires_at");

        b.HasIndex(x => new { x.BookingId, x.DispatchAttemptNumber, x.DriverId }).IsUnique();
        b.HasIndex(x => new { x.FactoryId, x.DriverId, x.ResponseStatus });

        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany(bk => bk.DriverNotifications)
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.Restrict);
    }
}
