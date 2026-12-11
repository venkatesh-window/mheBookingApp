using MHE.Domain.Enums;

namespace MHE.Application.DTOs;

public sealed record FactoryDispatchConfigDto(
    int InitialRadiusMeters,
    int RadiusIncrementMeters,
    int ExpansionIntervalSeconds,
    int MaxRadiusMeters,
    int ScheduledReleaseLeadMinutes,
    int ScheduledBookingGraceMinutes,
    int OtpTtlSeconds,
    int OtpMaxAttempts,
    double DelayThresholdSeconds,
    double RouteDeviationThresholdMeters,
    int RouteDeviationConsecutivePoints,
    double StaleLocationThresholdSeconds,
    double DriverHeartbeatTtlSeconds,
    bool ReNotifyAfterRejection,
    bool RequireEmployeeDeliveryConfirmation,
    int OtpResendCooldownSeconds = 30,
    int OtpLockoutSeconds = 300,
    double PickupGeofenceRadiusMeters = 35.0,
    double DeliveryGeofenceRadiusMeters = 35.0,
    double ArrivalMaxGpsAccuracyMeters = 30.0,
    double ArrivalMaxGpsAgeSeconds = 30.0);

public sealed record FactoryContextDto(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    string Timezone,
    double CenterLatitude,
    double CenterLongitude,
    double GeofenceRadiusMeters,
    string? GeofencePolygonGeoJson,
    ContextType ContextType,
    Guid? DriverId,
    string? DeviceOrStationCode,
    FactoryDispatchConfigDto DispatchConfig);

public sealed record FactoryLocationDto(
    Guid Id,
    string Code,
    string Name,
    string LocationType,
    string ZoneName,
    double Latitude,
    double Longitude,
    double? LocalX,
    double? LocalY,
    bool IsPickupAllowed,
    bool IsDropAllowed);

public sealed record FactoryRoadSegmentDto(
    Guid Id,
    string EdgeCode,
    string RoadType,
    double StartLatitude,
    double StartLongitude,
    double EndLatitude,
    double EndLongitude);

public sealed record MheTypeSummaryDto(
    Guid Id,
    string Code,
    string Name,
    string Description,
    decimal MinCapacityKg,
    decimal MaxCapacityKg,
    double DefaultSpeedMps,
    string IconKey,
    string? SpecsJson,
    int TotalOperationalUnits,
    int CurrentlyAvailableUnits);

public sealed record ProvisionTokenRequestDto(
    Guid FactoryId,
    string ContextType,
    Guid? DriverId,
    string DeviceOrStationCode,
    int? ExpiresInHours,
    string? AdminRole = null);

public sealed record ProvisionTokenResponseDto(
    Guid ProvisionedContextId,
    Guid FactoryId,
    string ContextType,
    Guid? DriverId,
    string DeviceOrStationCode,
    string Token,
    DateTimeOffset? ExpiresAtUtc,
    string? AdminRole = null);

public sealed record RoadEdgeStatusUpdateDto(string RoadStatus);

public sealed record ScheduledAvailableVehicleDto(
    Guid AssetId,
    string AssetNumber,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal CapacityKg);

public sealed record ScheduledAvailabilityResponseDto(
    DateTimeOffset WindowStartUtc,
    DateTimeOffset WindowEndUtc,
    int TotalMatchingOperationalVehicles,
    int AllocatedBookingsInWindow,
    int UnassignedScheduledBookingsInWindow,
    int NetAvailableVehicleCount,
    int QualifiedDriversCount,
    bool CanSchedule,
    string SummaryMessage,
    IReadOnlyList<ScheduledAvailableVehicleDto> AvailableVehicles);
