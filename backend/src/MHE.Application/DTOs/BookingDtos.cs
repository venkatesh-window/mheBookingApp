namespace MHE.Application.DTOs;

public sealed record BookingLocationInputDto(
    Guid? FactoryLocationId,
    string Label,
    double Latitude,
    double Longitude);

public sealed record CreateBookingRequestDto(
    Guid MheTypeId,
    decimal? RequiredCapacityKg,
    string BookingType,
    DateTimeOffset? ScheduledStartAt,
    int EstimatedDurationMinutes,
    string? RequestedStationLabel,
    BookingLocationInputDto Pickup,
    BookingLocationInputDto Drop,
    string? Notes);

public sealed record BookingLocationDto(
    string Role,
    Guid? FactoryLocationId,
    string Label,
    double Latitude,
    double Longitude);

public sealed record AllocatedMheSummaryDto(
    Guid AssetId,
    string AssetNumber,
    string MheTypeCode,
    string MheTypeName,
    decimal CapacityKg);

public sealed record AssignedDriverSummaryDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    double? CurrentLatitude,
    double? CurrentLongitude,
    DateTimeOffset? LastLocationAt);

public sealed record RouteSummaryDto(
    string LegType,
    double TotalDistanceMeters,
    double EstimatedDurationSeconds,
    IReadOnlyList<double[]> Polyline,
    IReadOnlyList<Guid> NodeIds,
    bool IsAvailable,
    string? UnavailableReason,
    Guid? RouteId = null,
    IReadOnlyList<Guid>? EdgeIds = null,
    Guid? StartNodeId = null,
    Guid? DestinationNodeId = null,
    string AlgorithmIdentifier = "ASTAR_HAVERSINE_V1",
    DateTimeOffset? CalculatedAtUtc = null,
    string RouteStatus = "VALID");

public sealed record BookingStatusHistoryDto(
    string? PreviousStatus,
    string NewStatus,
    string ActorType,
    string ActorId,
    string? Reason,
    DateTimeOffset OccurredAt);

public sealed record BookingResponseDto(
    Guid BookingId,
    string BookingReference,
    Guid FactoryId,
    string Status,
    string BookingType,
    bool IsScheduled,
    DateTimeOffset? ScheduledStartAt,
    int EstimatedDurationMinutes,
    DateTimeOffset? ScheduledReleaseAt,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal? RequiredCapacityKg,
    string? RequestedStationLabel,
    int DispatchAttemptNumber,
    int CurrentSearchRadiusMeters,
    int MaxSearchRadiusMeters,
    int ExpansionIntervalSeconds,
    DateTimeOffset? DispatchStartedAt,
    DateTimeOffset? NextRadiusExpansionAt,
    int EligibleDriversNotifiedCount,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    AllocatedMheSummaryDto? AllocatedMheAsset,
    AssignedDriverSummaryDto? AssignedDriver,
    RouteSummaryDto? ActiveRoute,
    string? PickupOtpForUserOnly,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? PickupVerifiedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<BookingStatusHistoryDto> History,
    DateTimeOffset? PickupOtpExpiresAtUtc = null,
    DateTimeOffset? PickupOtpResendAvailableAtUtc = null,
    DateTimeOffset? ArrivedAtPickupAt = null,
    DateTimeOffset? ArrivedAtDestinationAt = null,
    DateTimeOffset? DriverDeliverySubmittedAt = null,
    bool AwaitingEmployeeDeliveryConfirmation = false);

public sealed record CancelBookingRequestDto(string Reason);

public sealed record BookingSearchProgressDto(
    Guid BookingId,
    string BookingReference,
    string Status,
    int CurrentSearchRadiusMeters,
    int MaxSearchRadiusMeters,
    int ExpansionIntervalSeconds,
    DateTimeOffset? NextExpansionAtUtc,
    int EligibleDriversNotifiedCount);

public sealed record SearchingAvailableVehicleDto(
    string AssetNumber,
    string MheTypeName,
    double Latitude,
    double Longitude,
    double DistanceFromPickupMeters);
