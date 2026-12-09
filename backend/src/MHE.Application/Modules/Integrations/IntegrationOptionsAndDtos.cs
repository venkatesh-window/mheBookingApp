using MHE.Domain.Enums;

namespace MHE.Application.Modules.Integrations;

public sealed class EnterpriseAuthOptions
{
    public const string SectionName = "EnterpriseAuth";

    public bool Enabled { get; set; }
    public bool PreserveNoLoginPortals { get; set; } = true;
    public string ProviderName { get; set; } = "CAT_OIDC";
    public string Authority { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string JwksUri { get; set; } = string.Empty;
    public bool AllowHs256TestKey { get; set; }
    public string TestSigningSecret { get; set; } = string.Empty;
    public int ClockSkewSeconds { get; set; } = 60;
    public int ExchangeTokenHours { get; set; } = 8;

    public string SubjectClaim { get; set; } = "sub";
    public string EmailClaim { get; set; } = "email";
    public string DisplayNameClaim { get; set; } = "name";
    public string RoleClaim { get; set; } = "roles";
    public string FactoryCodeClaim { get; set; } = "plant_code";
    public string DriverCodeClaim { get; set; } = "driver_code";
    public string DepartmentClaim { get; set; } = "department";
    public string BadgeClaim { get; set; } = "badge_number";

    /// <summary>
    /// Maps external IdP role names to internal roles:
    /// SUPER_ADMIN, FACTORY_ADMIN, DISPATCH_OPERATOR, FLEET_MANAGER, READ_ONLY_AUDITOR,
    /// DRIVER_PORTAL, USER_PORTAL
    /// </summary>
    public Dictionary<string, string> RoleMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Maps external enterprise plant codes to internal Factory.Code values when different.
    /// </summary>
    public Dictionary<string, string> FactoryCodeMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class IntegrationEndpointOptions
{
    public EnterpriseProviderMode Mode { get; set; } = EnterpriseProviderMode.Disabled;
    public string ProviderName { get; set; } = "Unconfigured";
    public string BaseUrl { get; set; } = string.Empty;
    public string EndpointPath { get; set; } = string.Empty;
    public string AuthHeaderName { get; set; } = "X-Api-Key";
    public string ApiKey { get; set; } = string.Empty;
    public string BearerToken { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 5;
    public int MaxRetries { get; set; } = 3;
    public int InitialBackoffMs { get; set; } = 150;
    public int CircuitFailureThreshold { get; set; } = 3;
    public int CircuitOpenSeconds { get; set; } = 60;
}

public sealed class NotificationIntegrationOptions
{
    public EnterpriseProviderMode Mode { get; set; } = EnterpriseProviderMode.Disabled;
    public string ProviderName { get; set; } = "Unconfigured";
    public bool EmailEnabled { get; set; }
    public string EmailGatewayUrl { get; set; } = string.Empty;
    public bool SmsEnabled { get; set; }
    public string SmsGatewayUrl { get; set; } = string.Empty;
    public bool WebhookEnabled { get; set; }
    public string WebhookUrl { get; set; } = string.Empty;
    public string AuthHeaderName { get; set; } = "X-Api-Key";
    public string ApiKey { get; set; } = string.Empty;
    public string DefaultRecipientEmail { get; set; } = "dispatch-ops@plant.local";
    public string DefaultSmsRecipient { get; set; } = "+10000000000";
    public int TimeoutSeconds { get; set; } = 4;
    public int MaxRetries { get; set; } = 2;
    public int InitialBackoffMs { get; set; } = 100;
    public int CircuitFailureThreshold { get; set; } = 4;
    public int CircuitOpenSeconds { get; set; } = 60;
}

public sealed class EnterpriseIntegrationsOptions
{
    public const string SectionName = "EnterpriseIntegrations";

    public IntegrationEndpointOptions EmployeeDirectory { get; set; } = new();
    public IntegrationEndpointOptions DriverRoster { get; set; } = new();
    public IntegrationEndpointOptions MheInventory { get; set; } = new();
    public IntegrationEndpointOptions Maintenance { get; set; } = new();
    public NotificationIntegrationOptions Notifications { get; set; } = new();
}

public sealed record EnterpriseAuthStatusDto(
    bool OidcEnabled,
    bool PreserveNoLoginPortals,
    string ProviderName,
    string AuthorityConfigured,
    string AudienceConfigured,
    bool JwksConfigured,
    IReadOnlyDictionary<string, string> RoleMappings,
    IReadOnlyDictionary<string, string> FactoryCodeMappings);

public sealed record EnterpriseTokenExchangeRequestDto(
    string? AccessOrIdToken,
    string? DeviceOrStationCode);

public sealed record EnterpriseResolvedIdentityDto(
    string ExternalSubject,
    string ProviderName,
    Guid FactoryId,
    string FactoryCode,
    string ContextType,
    string? AdminRole,
    Guid? DriverId,
    string? DisplayName,
    string? Email,
    string? DepartmentCode);

public sealed record EnterpriseTokenExchangeResponseDto(
    Guid ProvisionedContextId,
    string ContextToken,
    DateTimeOffset ExpiresAtUtc,
    EnterpriseResolvedIdentityDto Identity);

public sealed record ClaimMappingPreviewRequestDto(
    string ExternalRole,
    string ExternalPlantCode,
    string? DriverCode);

public sealed record ClaimMappingPreviewResultDto(
    bool IsValid,
    string? ResolvedContextType,
    string? ResolvedAdminRole,
    string? ResolvedFactoryCode,
    Guid? ResolvedFactoryId,
    Guid? ResolvedDriverId,
    string Message);

public sealed record TriggerIntegrationSyncRequestDto(
    string? SyncMode,
    string? IdempotencyKey);

public sealed record CircuitStateDto(
    string Domain,
    string State,
    int ConsecutiveFailures,
    DateTimeOffset? OpenedUntilUtc,
    string? LastError);

public sealed record IntegrationDomainStatusDto(
    string Domain,
    string ProviderMode,
    string ProviderName,
    bool IsConfigured,
    string CircuitState,
    int ConsecutiveFailures,
    DateTimeOffset? CircuitOpenedUntilUtc,
    DateTimeOffset? LastSuccessfulSyncAtUtc,
    string? LastRunStatus,
    DateTimeOffset? LastRunAtUtc,
    int PendingDeadLetters);

public sealed record EnterpriseIntegrationsOverviewDto(
    string EnvironmentName,
    EnterpriseAuthStatusDto AuthStatus,
    IReadOnlyList<IntegrationDomainStatusDto> Domains,
    int TotalPendingDeadLetters);

public sealed record IntegrationSyncRunDto(
    Guid Id,
    Guid FactoryId,
    string Domain,
    string ProviderName,
    string ProviderMode,
    string SyncMode,
    string Status,
    string CorrelationId,
    string IdempotencyKey,
    int RecordsFetched,
    int RecordsApplied,
    int RecordsSkippedConflict,
    int RecordsFailed,
    DateTimeOffset? WatermarkBeforeUtc,
    DateTimeOffset? WatermarkAfterUtc,
    string? ErrorMessage,
    string TriggeredBy,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record IntegrationDeadLetterDto(
    Guid Id,
    Guid? FactoryId,
    string Domain,
    string OperationName,
    string IdempotencyKey,
    string CorrelationId,
    string ErrorCode,
    string ErrorMessage,
    int AttemptCount,
    int MaxRetries,
    string Status,
    DateTimeOffset? NextRetryAt,
    DateTimeOffset LastAttemptAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset CreatedAt);

public sealed record NotificationDeliveryLogDto(
    Guid Id,
    Guid FactoryId,
    Guid? BookingId,
    string Channel,
    string ProviderName,
    string TemplateKey,
    string RecipientAddress,
    string Subject,
    string BodyPreview,
    string IdempotencyKey,
    string Status,
    int AttemptCount,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeliveredAt);

public sealed record ExternalIdentityMappingDto(
    Guid Id,
    Guid FactoryId,
    string ProviderName,
    string ExternalSubject,
    string? ExternalEmail,
    string? DisplayName,
    string? ExternalRole,
    string MappedContextType,
    string? MappedAdminRole,
    Guid? MappedDriverId,
    string? DepartmentCode,
    bool IsActive,
    DateTimeOffset? LastAuthenticatedAt,
    DateTimeOffset UpdatedAt);
