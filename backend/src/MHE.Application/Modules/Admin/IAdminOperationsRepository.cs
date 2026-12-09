using MHE.Application.DTOs;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Admin;

public interface IOperationalAlertRepository
{
    Task<OperationalAlert> UpsertAlertAsync(
        Guid factoryId,
        OperationalAlertType alertType,
        AlertSeverity severity,
        string deduplicationKey,
        string title,
        string message,
        Guid? bookingId,
        Guid? driverId,
        Guid? mheAssetId,
        Guid? edgeId,
        string? metadataJson,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<IReadOnlyList<OperationalAlertDto>> ListAlertsAsync(
        Guid factoryId,
        AlertStatus? status,
        AlertSeverity? severity,
        OperationalAlertType? alertType,
        int page,
        int pageSize,
        CancellationToken ct = default);

    Task<OperationalAlert?> GetAlertByIdAsync(Guid factoryId, Guid alertId, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public interface IAdminOperationsRepository
{
    Task<AdminDashboardSummaryDto> GetDashboardSummaryAsync(Guid factoryId, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<LiveOperationsMapDto> GetLiveOperationsMapAsync(Guid factoryId, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AnalyticsReportDto> GetAnalyticsReportAsync(Guid factoryId, DateTimeOffset fromUtc, DateTimeOffset toUtc, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<IReadOnlyList<AuditLogEntryDto>> GetAuditLogsAsync(
        Guid factoryId,
        string? action,
        string? actorType,
        string? entityType,
        string? outcome,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        int page,
        int pageSize,
        CancellationToken ct = default);
    Task<SystemHealthMetricsDto> GetSystemHealthMetricsAsync(DateTimeOffset utcNow, double uptimeSeconds, bool redisEnabled, string envName, CancellationToken ct = default);

    // Master Data CRUD & Diagnostics
    Task<IReadOnlyList<AdminFactoryDto>> ListFactoriesAsync(Guid? scopedFactoryId, CancellationToken ct = default);
    Task<AdminFactoryDto> CreateFactoryAsync(CreateFactoryRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AdminFactoryDto> UpdateFactoryAsync(Guid factoryId, UpdateFactoryRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);

    Task<IReadOnlyList<AdminMheTypeDto>> ListMheTypesAsync(Guid factoryId, CancellationToken ct = default);
    Task<AdminMheTypeDto> CreateMheTypeAsync(Guid factoryId, UpsertMheTypeRequestDto req, CancellationToken ct = default);
    Task<AdminMheTypeDto> UpdateMheTypeAsync(Guid factoryId, Guid mheTypeId, UpsertMheTypeRequestDto req, CancellationToken ct = default);

    Task<IReadOnlyList<AdminMheAssetDto>> ListMheAssetsAsync(Guid factoryId, CancellationToken ct = default);
    Task<AdminMheAssetDto> CreateMheAssetAsync(Guid factoryId, UpsertMheAssetRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AdminMheAssetDto> UpdateMheAssetAsync(Guid factoryId, Guid assetId, UpsertMheAssetRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AdminMheAssetDto> UpdateMheAssetStatusAsync(Guid factoryId, Guid assetId, MheOperationalStatus status, DateTimeOffset utcNow, CancellationToken ct = default);

    Task<IReadOnlyList<AdminDriverDto>> ListDriversAsync(Guid factoryId, CancellationToken ct = default);
    Task<AdminDriverDto> CreateDriverAsync(Guid factoryId, UpsertDriverRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AdminDriverDto> UpdateDriverAsync(Guid factoryId, Guid driverId, UpsertDriverRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);
    Task<AdminDriverDto> AddDriverQualificationAsync(Guid factoryId, Guid driverId, AddDriverQualificationRequestDto req, DateTimeOffset utcNow, CancellationToken ct = default);

    Task<IReadOnlyList<FactoryLocationDto>> ListLocationsAsync(Guid factoryId, CancellationToken ct = default);
    Task<FactoryLocationDto> CreateLocationAsync(Guid factoryId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default);
    Task<FactoryLocationDto> UpdateLocationAsync(Guid factoryId, Guid locationId, UpsertFactoryLocationRequestDto req, CancellationToken ct = default);

    Task<(IReadOnlyList<LiveOperationsRoadNodeDto> Nodes, IReadOnlyList<LiveOperationsRoadEdgeDto> Edges)> GetRoadNetworkAsync(Guid factoryId, CancellationToken ct = default);
    Task<LiveOperationsRoadNodeDto> CreateRoadNodeAsync(Guid factoryId, UpsertRoadNodeRequestDto req, CancellationToken ct = default);
    Task<LiveOperationsRoadEdgeDto> CreateRoadEdgeAsync(Guid factoryId, UpsertRoadEdgeRequestDto req, CancellationToken ct = default);
    Task<LiveOperationsRoadEdgeDto> UpdateRoadEdgeAsync(Guid factoryId, Guid edgeId, UpsertRoadEdgeRequestDto req, CancellationToken ct = default);
    Task<RoadNetworkValidationDto> ValidateRoadNetworkAsync(Guid factoryId, CancellationToken ct = default);

    Task<IReadOnlyList<ProvisionedContextSummaryDto>> ListProvisionedContextsAsync(Guid factoryId, CancellationToken ct = default);
}
