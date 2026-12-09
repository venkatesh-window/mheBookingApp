namespace MHE.Application.DTOs;

public sealed record AdminDashboardSummaryDto(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    DateTimeOffset GeneratedAtUtc,
    int TotalBookings24h,
    int ActiveBookings,
    int SearchingBookings,
    int CompletedBookings24h,
    int CancelledOrFailedBookings24h,
    int TotalMheUnits,
    int OperationalMheUnits,
    int AvailableMheUnits,
    int AllocatedOrInUseMheUnits,
    double LiveFleetUtilizationPercent,
    int TotalDrivers,
    int OnlineDrivers,
    int OnTripDrivers,
    int OpenAlertsCount,
    int CriticalOpenAlertsCount,
    int AcknowledgedAlertsCount,
    int RouteDeviations24h,
    double? AverageGpsPipelineLatencyMs);

public sealed record LiveOperationsMapMheDto(
    Guid DriverId,
    string DriverCode,
    string DriverName,
    string AvailabilityStatus,
    bool IsOnline,
    Guid? MheAssetId,
    string? MheAssetNumber,
    string? MheTypeCode,
    Guid? ActiveBookingId,
    string? ActiveBookingReference,
    double? Latitude,
    double? Longitude,
    double? MapMatchConfidence,
    string? ProcessingMode,
    bool IsGpsStale,
    DateTimeOffset? LastLocationAtUtc);

public sealed record LiveOperationsBookingDto(
    Guid BookingId,
    string BookingReference,
    string Status,
    string MheTypeCode,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    RouteSummaryDto? ActiveRoute);

public sealed record LiveOperationsRoadNodeDto(
    Guid Id,
    string NodeCode,
    string Name,
    string NodeType,
    double Latitude,
    double Longitude,
    bool IsRestrictedZone);

public sealed record LiveOperationsRoadEdgeDto(
    Guid Id,
    string EdgeCode,
    Guid StartNodeId,
    Guid EndNodeId,
    double StartLatitude,
    double StartLongitude,
    double EndLatitude,
    double EndLongitude,
    double DistanceMeters,
    double SpeedLimitMps,
    bool IsOneWay,
    string RoadStatus,
    bool IsRestrictedZone);

public sealed record OperationalAlertDto(
    Guid Id,
    Guid FactoryId,
    Guid? BookingId,
    Guid? DriverId,
    Guid? MheAssetId,
    Guid? EdgeId,
    string AlertType,
    string Severity,
    string Status,
    string DeduplicationKey,
    string Title,
    string Message,
    int OccurrenceCount,
    string? AcknowledgedBy,
    DateTimeOffset? AcknowledgedAtUtc,
    string? AssignedOperator,
    DateTimeOffset? AssignedAtUtc,
    string? ResolutionNotes,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAtUtc,
    DateTimeOffset FirstOccurredAtUtc,
    DateTimeOffset LastOccurredAtUtc);

public sealed record LiveOperationsMapDto(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    double CenterLatitude,
    double CenterLongitude,
    double GeofenceRadiusMeters,
    string? GeofencePolygonGeoJson,
    IReadOnlyList<FactoryLocationDto> Locations,
    IReadOnlyList<LiveOperationsRoadNodeDto> RoadNodes,
    IReadOnlyList<LiveOperationsRoadEdgeDto> RoadEdges,
    IReadOnlyList<LiveOperationsMapMheDto> ActiveOperators,
    IReadOnlyList<LiveOperationsBookingDto> ActiveBookings,
    IReadOnlyList<OperationalAlertDto> OpenAlerts);

public sealed record AlertOperatorActionRequestDto(string? Notes = null, string? AssignedOperator = null);

public sealed record AnalyticsAssetUtilizationDto(
    Guid AssetId,
    string AssetNumber,
    string MheTypeCode,
    double AssignedOperatingSeconds,
    double AvailableWindowSeconds,
    double UtilizationPercent);

public sealed record AnalyticsDriverPerformanceDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    int CompletedTrips,
    double TotalAssignedSeconds,
    int DeviationCount);

public sealed record AnalyticsReportDto(
    Guid FactoryId,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    string UtilizationFormulaDescription,
    int TotalBookings,
    int CompletedBookings,
    int CancelledBookings,
    int DriverNotFoundBookings,
    double CompletionRatePercent,
    double AverageDispatchSearchSeconds,
    double AverageTripDurationSeconds,
    double OverallMheUtilizationPercent,
    int RouteDeviationCount,
    int OtpLockoutCount,
    int DelayReportCount,
    double? AveragePipelineLatencyMs,
    IReadOnlyList<AnalyticsAssetUtilizationDto> AssetUtilization,
    IReadOnlyList<AnalyticsDriverPerformanceDto> DriverPerformance);

public sealed record AdminFactoryDto(
    Guid Id,
    string Code,
    string Name,
    string Timezone,
    double CenterLatitude,
    double CenterLongitude,
    double GeofenceRadiusMeters,
    bool IsActive,
    FactoryDispatchConfigDto DispatchConfig,
    DateTimeOffset CreatedAtUtc,
    bool IsPilot = false);

public sealed record CreateFactoryRequestDto(
    string Code,
    string Name,
    string Timezone,
    double CenterLatitude,
    double CenterLongitude,
    double GeofenceRadiusMeters,
    string? GeofencePolygonGeoJson = null,
    bool IsPilot = false);

public sealed record UpdateFactoryRequestDto(
    string Name,
    string Timezone,
    double CenterLatitude,
    double CenterLongitude,
    double GeofenceRadiusMeters,
    bool IsActive,
    string? GeofencePolygonGeoJson = null,
    bool IsPilot = false);

public sealed record AdminMheTypeDto(
    Guid Id,
    Guid FactoryId,
    string Code,
    string Name,
    string Description,
    decimal MinCapacityKg,
    decimal MaxCapacityKg,
    double DefaultSpeedMps,
    string IconKey,
    bool IsActive);

public sealed record UpsertMheTypeRequestDto(
    string Code,
    string Name,
    string Description,
    decimal MinCapacityKg,
    decimal MaxCapacityKg,
    double DefaultSpeedMps,
    string IconKey = "forklift",
    bool IsActive = true);

public sealed record AdminMheAssetDto(
    Guid Id,
    Guid FactoryId,
    Guid MheTypeId,
    string MheTypeCode,
    string AssetNumber,
    decimal CapacityKg,
    string OperationalStatus,
    string AvailabilityStatus,
    Guid? CurrentBookingId);

public sealed record UpsertMheAssetRequestDto(
    Guid MheTypeId,
    string AssetNumber,
    decimal CapacityKg,
    string OperationalStatus = "OPERATIONAL");

public sealed record UpdateMheStatusRequestDto(string OperationalStatus);

public sealed record AdminDriverDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    string BadgeNumber,
    bool IsActive,
    bool FactoryAssignmentActive,
    string AvailabilityStatus,
    bool IsOnline,
    IReadOnlyList<string> QualifiedMheTypeCodes);

public sealed record UpsertDriverRequestDto(
    string DriverCode,
    string DisplayName,
    string BadgeNumber,
    bool IsActive = true);

public sealed record AddDriverQualificationRequestDto(
    Guid MheTypeId,
    string CertificationCode,
    DateTimeOffset? ValidUntilUtc = null);

public sealed record UpsertFactoryLocationRequestDto(
    string Code,
    string Name,
    string LocationType,
    string ZoneName,
    double Latitude,
    double Longitude,
    bool IsPickupAllowed = true,
    bool IsDropAllowed = true,
    bool IsActive = true);

public sealed record UpsertRoadNodeRequestDto(
    string NodeCode,
    string Name,
    string NodeType,
    double Latitude,
    double Longitude,
    bool IsRestrictedZone = false,
    bool IsActive = true);

public sealed record UpsertRoadEdgeRequestDto(
    Guid StartNodeId,
    Guid EndNodeId,
    string EdgeCode,
    double SpeedLimitMps,
    string RoadType = "MAIN_AISLE",
    bool IsOneWay = false,
    string RoadStatus = "OPEN",
    bool IsRestrictedZone = false,
    double? MaxWeightKg = null,
    double? MaxHeightMeters = null,
    double? MaxWidthMeters = null,
    IReadOnlyList<string>? AllowedMheTypeCodes = null);

public sealed record RoadNetworkValidationDto(
    Guid FactoryId,
    int TotalNodes,
    int TotalEdges,
    int OpenEdges,
    IReadOnlyList<string> DisconnectedNodeCodes,
    IReadOnlyList<string> DeadEndNodeCodes,
    IReadOnlyList<string> LocationsFarFromRoadCodes,
    bool IsHealthy);

public sealed record ProvisionedContextSummaryDto(
    Guid Id,
    Guid FactoryId,
    string ContextType,
    string? AdminRole,
    Guid? DriverId,
    string DeviceOrStationCode,
    string TokenKeyId,
    bool IsRevoked,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset CreatedAtUtc);

public sealed record AuditLogEntryDto(
    Guid Id,
    Guid FactoryId,
    string ActorType,
    string ActorId,
    string Action,
    string EntityType,
    string EntityId,
    string Outcome,
    string? MetadataJson,
    string? CorrelationId,
    DateTimeOffset OccurredAtUtc);

public sealed record SystemHealthMetricsDto(
    string ServiceStatus,
    DateTimeOffset TimestampUtc,
    double UptimeSeconds,
    bool DatabaseConnected,
    double DatabaseProbeLatencyMs,
    bool PostGisAvailable,
    bool RedisEnabled,
    int TotalFactories,
    int ActiveTrackingSessions,
    int OpenOperationalAlerts,
    string EnvironmentName);
