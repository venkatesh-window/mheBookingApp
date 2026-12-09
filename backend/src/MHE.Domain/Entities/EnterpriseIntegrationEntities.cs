using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class ExternalIdentityMapping : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string ExternalSubject { get; set; } = string.Empty;
    public string? ExternalEmail { get; set; }
    public string? DisplayName { get; set; }
    public string? ExternalRole { get; set; }
    public ContextType MappedContextType { get; set; }
    public AdminRole? MappedAdminRole { get; set; }
    public Guid? MappedDriverId { get; set; }
    public string? DepartmentCode { get; set; }
    public string? BadgeNumber { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastAuthenticatedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public Driver? MappedDriver { get; set; }
}

public sealed class IntegrationSyncRun : EntityBase
{
    public Guid FactoryId { get; set; }
    public IntegrationDomain Domain { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public EnterpriseProviderMode ProviderMode { get; set; }
    public IntegrationSyncMode SyncMode { get; set; }
    public IntegrationSyncStatus Status { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public int RecordsFetched { get; set; }
    public int RecordsApplied { get; set; }
    public int RecordsSkippedConflict { get; set; }
    public int RecordsFailed { get; set; }
    public DateTimeOffset? WatermarkBeforeUtc { get; set; }
    public DateTimeOffset? WatermarkAfterUtc { get; set; }
    public string? SummaryJson { get; set; }
    public string? ErrorMessage { get; set; }
    public string TriggeredBy { get; set; } = string.Empty;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }

    public Factory Factory { get; set; } = null!;
}

public sealed class IntegrationDeadLetter : EntityBase
{
    public Guid? FactoryId { get; set; }
    public IntegrationDomain Domain { get; set; }
    public string OperationName { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public string ErrorCode { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public int AttemptCount { get; set; } = 1;
    public int MaxRetries { get; set; } = 3;
    public DeadLetterStatus Status { get; set; } = DeadLetterStatus.PendingRetry;
    public DateTimeOffset? NextRetryAt { get; set; }
    public DateTimeOffset LastAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class IntegrationCheckpoint : EntityBase
{
    public Guid FactoryId { get; set; }
    public IntegrationDomain Domain { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public DateTimeOffset? LastSuccessfulSyncAt { get; set; }
    public string? LastCursor { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
}

public sealed class NotificationDeliveryLog : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid? BookingId { get; set; }
    public NotificationChannelType Channel { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public string TemplateKey { get; set; } = string.Empty;
    public string RecipientAddress { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string BodyPreview { get; set; } = string.Empty;
    public string IdempotencyKey { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int AttemptCount { get; set; } = 1;
    public string? ErrorMessage { get; set; }
    public string? CorrelationId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeliveredAt { get; set; }

    public Factory Factory { get; set; } = null!;
}
