using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence.Configurations;

public sealed class OperationalAlertConfiguration : IEntityTypeConfiguration<OperationalAlert>
{
    public void Configure(EntityTypeBuilder<OperationalAlert> b)
    {
        b.ToTable("operational_alerts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.DriverId).HasColumnName("driver_id");
        b.Property(x => x.MheAssetId).HasColumnName("mhe_asset_id");
        b.Property(x => x.EdgeId).HasColumnName("edge_id");
        b.Property(x => x.AlertType).HasColumnName("alert_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<OperationalAlertType>());
        b.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(16).HasConversion(new SnakeUpperEnumConverter<AlertSeverity>());
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<AlertStatus>());
        b.Property(x => x.DeduplicationKey).HasColumnName("deduplication_key").HasMaxLength(128).IsRequired();
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(x => x.Message).HasColumnName("message").HasMaxLength(1000).IsRequired();
        b.Property(x => x.MetadataJson).HasColumnName("metadata_json").HasColumnType("jsonb");
        b.Property(x => x.OccurrenceCount).HasColumnName("occurrence_count").HasDefaultValue(1);
        b.Property(x => x.AcknowledgedBy).HasColumnName("acknowledged_by").HasMaxLength(128);
        b.Property(x => x.AcknowledgedAt).HasColumnName("acknowledged_at");
        b.Property(x => x.AssignedOperator).HasColumnName("assigned_operator").HasMaxLength(128);
        b.Property(x => x.AssignedAt).HasColumnName("assigned_at");
        b.Property(x => x.ResolutionNotes).HasColumnName("resolution_notes").HasMaxLength(1000);
        b.Property(x => x.ResolvedBy).HasColumnName("resolved_by").HasMaxLength(128);
        b.Property(x => x.ResolvedAt).HasColumnName("resolved_at");
        b.Property(x => x.FirstOccurredAt).HasColumnName("first_occurred_at");
        b.Property(x => x.LastOccurredAt).HasColumnName("last_occurred_at");

        b.HasIndex(x => new { x.FactoryId, x.Status, x.Severity, x.LastOccurredAt });
        b.HasIndex(x => new { x.FactoryId, x.DeduplicationKey })
            .HasFilter("status <> 'RESOLVED'");

        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Driver).WithMany().HasForeignKey(x => x.DriverId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class PilotFeedbackConfiguration : IEntityTypeConfiguration<PilotFeedback>
{
    public void Configure(EntityTypeBuilder<PilotFeedback> b)
    {
        b.ToTable("pilot_feedbacks");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.BookingReference).HasColumnName("booking_reference").HasMaxLength(64);
        b.Property(x => x.Source).HasColumnName("source").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<PilotFeedbackSource>());
        b.Property(x => x.Category).HasColumnName("category").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<PilotFeedbackCategory>());
        b.Property(x => x.Severity).HasColumnName("severity").HasMaxLength(16).HasConversion(new SnakeUpperEnumConverter<AlertSeverity>());
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<PilotFeedbackStatus>());
        b.Property(x => x.ReporterActorId).HasColumnName("reporter_actor_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        b.Property(x => x.Description).HasColumnName("description").HasMaxLength(2000).IsRequired();
        b.Property(x => x.EnvironmentLabel).HasColumnName("environment_label").HasMaxLength(32).IsRequired();
        b.Property(x => x.ResolutionNotes).HasColumnName("resolution_notes").HasMaxLength(1000);
        b.Property(x => x.ReviewedBy).HasColumnName("reviewed_by").HasMaxLength(128);
        b.Property(x => x.ReviewedAt).HasColumnName("reviewed_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => new { x.FactoryId, x.Status, x.CreatedAt });

        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Booking)
            .WithMany()
            .HasForeignKey(x => new { x.FactoryId, x.BookingId })
            .HasPrincipalKey(bk => new { bk.FactoryId, bk.Id })
            .OnDelete(DeleteBehavior.SetNull);
    }
}
