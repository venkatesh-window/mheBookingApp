using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Integrations;

public sealed record ExternalEmployeeRecord(
    string ExternalSubject,
    string FactoryCode,
    string DisplayName,
    string? Email,
    string RoleCode,
    string? DepartmentCode,
    string? BadgeNumber,
    bool IsActive,
    DateTimeOffset UpdatedAtUtc);

public sealed record ExternalDriverCertificationRecord(
    string MheTypeCode,
    string CertificationCode,
    DateTimeOffset ValidFromUtc,
    DateTimeOffset? ValidUntilUtc,
    bool IsActive);

public sealed record ExternalDriverRecord(
    string DriverCode,
    string FactoryCode,
    string DisplayName,
    string BadgeNumber,
    bool IsActive,
    bool IsPrimaryFactory,
    IReadOnlyList<ExternalDriverCertificationRecord> Certifications,
    DateTimeOffset UpdatedAtUtc);

public sealed record ExternalMheAssetRecord(
    string AssetNumber,
    string FactoryCode,
    string MheTypeCode,
    decimal CapacityKg,
    string? HomeLocationCode,
    MheOperationalStatus OperationalStatus,
    bool IsRetired,
    DateTimeOffset UpdatedAtUtc);

public sealed record ExternalMaintenanceEventRecord(
    string WorkOrderNumber,
    string FactoryCode,
    string AssetNumber,
    AlertSeverity Severity,
    bool BlocksDispatch,
    bool IsCleared,
    MheOperationalStatus TargetStatus,
    string Reason,
    DateTimeOffset ReportedAtUtc);

public sealed record NotificationDispatchRequest(
    Guid FactoryId,
    Guid? BookingId,
    string TemplateKey,
    string BookingReference,
    string RecipientAddress,
    IReadOnlyDictionary<string, string> Variables,
    string IdempotencyKey,
    string? CorrelationId = null);

public interface IEmployeeDirectoryAdapter
{
    EnterpriseProviderMode Mode { get; }
    string ProviderName { get; }
    Task<IReadOnlyList<ExternalEmployeeRecord>> FetchEmployeesAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default);
}

public interface IDriverRosterAdapter
{
    EnterpriseProviderMode Mode { get; }
    string ProviderName { get; }
    Task<IReadOnlyList<ExternalDriverRecord>> FetchDriversAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default);
}

public interface IMheInventoryAdapter
{
    EnterpriseProviderMode Mode { get; }
    string ProviderName { get; }
    Task<IReadOnlyList<ExternalMheAssetRecord>> FetchAssetsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default);
}

public interface IMaintenanceSystemAdapter
{
    EnterpriseProviderMode Mode { get; }
    string ProviderName { get; }
    Task<IReadOnlyList<ExternalMaintenanceEventRecord>> FetchMaintenanceEventsAsync(
        string factoryCode,
        DateTimeOffset? updatedSinceUtc,
        CancellationToken ct = default);
}

public interface INotificationDeliveryChannel
{
    NotificationChannelType ChannelType { get; }
    EnterpriseProviderMode Mode { get; }
    string ProviderName { get; }
    bool IsEnabled { get; }
    Task SendAsync(
        NotificationChannelType channel,
        string recipient,
        string subject,
        string body,
        NotificationDispatchRequest request,
        CancellationToken ct = default);
}

public interface IEnterpriseIdentityService
{
    EnterpriseAuthStatusDto GetStatus();
    Task<EnterpriseResolvedIdentityDto> ValidateExternalTokenAsync(
        string rawJwt,
        CancellationToken ct = default);
    Task<EnterpriseTokenExchangeResponseDto> ExchangeExternalTokenAsync(
        string rawJwt,
        string? deviceOrStationCode,
        CancellationToken ct = default);
    Task<ClaimMappingPreviewResultDto> PreviewClaimMappingAsync(
        ClaimMappingPreviewRequestDto request,
        CancellationToken ct = default);
    Task RevokeEnterpriseSessionAsync(Guid provisionedContextId, CancellationToken ct = default);
}

public interface IEnterpriseNotificationDispatcher
{
    Task DispatchEventAsync(
        Guid factoryId,
        Guid? bookingId,
        string templateKey,
        string bookingReference,
        IReadOnlyDictionary<string, string> variables,
        string idempotencyKey,
        string? correlationId = null,
        CancellationToken ct = default);
}

public interface ICircuitBreakerRegistry
{
    bool CanExecute(IntegrationDomain domain, DateTimeOffset utcNow, out DateTimeOffset? openedUntilUtc);
    void RecordSuccess(IntegrationDomain domain);
    void RecordFailure(IntegrationDomain domain, int failureThreshold, TimeSpan openDuration, DateTimeOffset utcNow, string error);
    CircuitStateDto GetState(IntegrationDomain domain, DateTimeOffset utcNow);
}

public interface IEnterpriseIntegrationRepository
{
    Task<IntegrationSyncRun?> GetSyncRunByIdempotencyAsync(
        Guid factoryId,
        IntegrationDomain domain,
        string idempotencyKey,
        CancellationToken ct = default);
    Task AddSyncRunAsync(IntegrationSyncRun run, CancellationToken ct = default);
    Task<IReadOnlyList<IntegrationSyncRun>> ListSyncRunsAsync(
        Guid factoryId,
        IntegrationDomain? domain,
        int take,
        CancellationToken ct = default);
    Task<IntegrationCheckpoint?> GetCheckpointAsync(
        Guid factoryId,
        IntegrationDomain domain,
        CancellationToken ct = default);
    Task UpsertCheckpointAsync(
        Guid factoryId,
        IntegrationDomain domain,
        string providerName,
        DateTimeOffset syncTimestampUtc,
        string? cursor,
        CancellationToken ct = default);
    Task AddDeadLetterAsync(IntegrationDeadLetter deadLetter, CancellationToken ct = default);
    Task<IntegrationDeadLetter?> GetDeadLetterAsync(Guid deadLetterId, CancellationToken ct = default);
    Task<IReadOnlyList<IntegrationDeadLetter>> ListDeadLettersAsync(
        Guid? factoryId,
        DeadLetterStatus? status,
        int take,
        CancellationToken ct = default);
    Task<int> CountPendingDeadLettersAsync(Guid factoryId, IntegrationDomain? domain = null, CancellationToken ct = default);
    Task<IReadOnlyList<ExternalIdentityMapping>> ListIdentityMappingsAsync(
        Guid factoryId,
        int take,
        CancellationToken ct = default);
    Task<bool> HasNotificationDeliveryAsync(
        Guid factoryId,
        string idempotencyKey,
        NotificationChannelType channel,
        CancellationToken ct = default);
    Task AddNotificationDeliveryLogAsync(NotificationDeliveryLog log, CancellationToken ct = default);
    Task<IReadOnlyList<NotificationDeliveryLog>> ListNotificationDeliveryLogsAsync(
        Guid factoryId,
        int take,
        CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public sealed record SyncBatchApplyResult(
    int Applied,
    int SkippedConflict,
    int Failed,
    IReadOnlyList<string> Notes);

public interface IEnterpriseSyncApplier
{
    Task<SyncBatchApplyResult> ApplyEmployeesAsync(
        Guid factoryId,
        string providerName,
        IReadOnlyList<ExternalEmployeeRecord> records,
        CancellationToken ct = default);

    Task<SyncBatchApplyResult> ApplyDriversAsync(
        Guid factoryId,
        IReadOnlyList<ExternalDriverRecord> records,
        CancellationToken ct = default);

    Task<SyncBatchApplyResult> ApplyMheAssetsAsync(
        Guid factoryId,
        IReadOnlyList<ExternalMheAssetRecord> records,
        CancellationToken ct = default);

    Task<SyncBatchApplyResult> ApplyMaintenanceEventsAsync(
        Guid factoryId,
        IReadOnlyList<ExternalMaintenanceEventRecord> records,
        CancellationToken ct = default);
}
