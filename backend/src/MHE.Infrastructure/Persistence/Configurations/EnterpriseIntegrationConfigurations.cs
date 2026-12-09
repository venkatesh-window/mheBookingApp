using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence.Configurations;

public sealed class ExternalIdentityMappingConfiguration : IEntityTypeConfiguration<ExternalIdentityMapping>
{
    public void Configure(EntityTypeBuilder<ExternalIdentityMapping> b)
    {
        b.ToTable("external_identity_mappings");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.ProviderName).HasColumnName("provider_name").HasMaxLength(64).IsRequired();
        b.Property(x => x.ExternalSubject).HasColumnName("external_subject").HasMaxLength(200).IsRequired();
        b.Property(x => x.ExternalEmail).HasColumnName("external_email").HasMaxLength(200);
        b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(160);
        b.Property(x => x.ExternalRole).HasColumnName("external_role").HasMaxLength(120);
        b.Property(x => x.MappedContextType).HasColumnName("mapped_context_type").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<ContextType>());
        b.Property(x => x.MappedAdminRole).HasColumnName("mapped_admin_role").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<AdminRole>());
        b.Property(x => x.MappedDriverId).HasColumnName("mapped_driver_id");
        b.Property(x => x.DepartmentCode).HasColumnName("department_code").HasMaxLength(64);
        b.Property(x => x.BadgeNumber).HasColumnName("badge_number").HasMaxLength(64);
        b.Property(x => x.IsActive).HasColumnName("is_active");
        b.Property(x => x.LastAuthenticatedAt).HasColumnName("last_authenticated_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => new { x.FactoryId, x.ProviderName, x.ExternalSubject }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.MappedDriver).WithMany().HasForeignKey(x => x.MappedDriverId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class IntegrationSyncRunConfiguration : IEntityTypeConfiguration<IntegrationSyncRun>
{
    public void Configure(EntityTypeBuilder<IntegrationSyncRun> b)
    {
        b.ToTable("integration_sync_runs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Domain).HasColumnName("domain").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<IntegrationDomain>());
        b.Property(x => x.ProviderName).HasColumnName("provider_name").HasMaxLength(96).IsRequired();
        b.Property(x => x.ProviderMode).HasColumnName("provider_mode").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<EnterpriseProviderMode>());
        b.Property(x => x.SyncMode).HasColumnName("sync_mode").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<IntegrationSyncMode>());
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<IntegrationSyncStatus>());
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(160).IsRequired();
        b.Property(x => x.RecordsFetched).HasColumnName("records_fetched");
        b.Property(x => x.RecordsApplied).HasColumnName("records_applied");
        b.Property(x => x.RecordsSkippedConflict).HasColumnName("records_skipped_conflict");
        b.Property(x => x.RecordsFailed).HasColumnName("records_failed");
        b.Property(x => x.WatermarkBeforeUtc).HasColumnName("watermark_before_utc");
        b.Property(x => x.WatermarkAfterUtc).HasColumnName("watermark_after_utc");
        b.Property(x => x.SummaryJson).HasColumnName("summary_json").HasColumnType("jsonb");
        b.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(1500);
        b.Property(x => x.TriggeredBy).HasColumnName("triggered_by").HasMaxLength(128).IsRequired();
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");

        b.HasIndex(x => new { x.FactoryId, x.Domain, x.StartedAt });
        b.HasIndex(x => new { x.FactoryId, x.Domain, x.IdempotencyKey }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class IntegrationDeadLetterConfiguration : IEntityTypeConfiguration<IntegrationDeadLetter>
{
    public void Configure(EntityTypeBuilder<IntegrationDeadLetter> b)
    {
        b.ToTable("integration_dead_letters");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Domain).HasColumnName("domain").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<IntegrationDomain>());
        b.Property(x => x.OperationName).HasColumnName("operation_name").HasMaxLength(128).IsRequired();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(160).IsRequired();
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128).IsRequired();
        b.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired();
        b.Property(x => x.ErrorCode).HasColumnName("error_code").HasMaxLength(64).IsRequired();
        b.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(1500).IsRequired();
        b.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        b.Property(x => x.MaxRetries).HasColumnName("max_retries");
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<DeadLetterStatus>());
        b.Property(x => x.NextRetryAt).HasColumnName("next_retry_at");
        b.Property(x => x.LastAttemptAt).HasColumnName("last_attempt_at");
        b.Property(x => x.ResolvedAt).HasColumnName("resolved_at");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");

        b.HasIndex(x => new { x.Status, x.NextRetryAt });
        b.HasIndex(x => new { x.FactoryId, x.Domain, x.CreatedAt });
    }
}

public sealed class IntegrationCheckpointConfiguration : IEntityTypeConfiguration<IntegrationCheckpoint>
{
    public void Configure(EntityTypeBuilder<IntegrationCheckpoint> b)
    {
        b.ToTable("integration_checkpoints");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.Domain).HasColumnName("domain").HasMaxLength(32).HasConversion(new SnakeUpperEnumConverter<IntegrationDomain>());
        b.Property(x => x.ProviderName).HasColumnName("provider_name").HasMaxLength(96).IsRequired();
        b.Property(x => x.LastSuccessfulSyncAt).HasColumnName("last_successful_sync_at");
        b.Property(x => x.LastCursor).HasColumnName("last_cursor").HasMaxLength(256);
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");

        b.HasIndex(x => new { x.FactoryId, x.Domain }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class NotificationDeliveryLogConfiguration : IEntityTypeConfiguration<NotificationDeliveryLog>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveryLog> b)
    {
        b.ToTable("notification_delivery_logs");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.FactoryId).HasColumnName("factory_id");
        b.Property(x => x.BookingId).HasColumnName("booking_id");
        b.Property(x => x.Channel).HasColumnName("channel").HasMaxLength(24).HasConversion(new SnakeUpperEnumConverter<NotificationChannelType>());
        b.Property(x => x.ProviderName).HasColumnName("provider_name").HasMaxLength(96).IsRequired();
        b.Property(x => x.TemplateKey).HasColumnName("template_key").HasMaxLength(64).IsRequired();
        b.Property(x => x.RecipientAddress).HasColumnName("recipient_address").HasMaxLength(200).IsRequired();
        b.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(240).IsRequired();
        b.Property(x => x.BodyPreview).HasColumnName("body_preview").HasMaxLength(600).IsRequired();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(160).IsRequired();
        b.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        b.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        b.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(1000);
        b.Property(x => x.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128);
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.DeliveredAt).HasColumnName("delivered_at");

        b.HasIndex(x => new { x.FactoryId, x.CreatedAt });
        b.HasIndex(x => new { x.FactoryId, x.IdempotencyKey, x.Channel }).IsUnique();
        b.HasOne(x => x.Factory).WithMany().HasForeignKey(x => x.FactoryId).OnDelete(DeleteBehavior.Restrict);
    }
}
