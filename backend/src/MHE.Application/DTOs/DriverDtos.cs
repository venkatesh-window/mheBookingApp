namespace MHE.Application.DTOs;

public sealed record EquipmentAttributesDto(
    string? AssignedTo,
    string? Supervisor,
    string? Bay,
    string? DeviceImei,
    string? YearMf,
    string? MovingType,
    string? Make,
    string? MachineModel,
    string? CapacityName,
    string? Vsm,
    string? Nomenclature,
    string? InTime,
    string? OutTime,
    string? LastUpdatedTime);

public sealed record DriverCheckedOutMheDto(
    Guid AssetId,
    string AssetNumber,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal CapacityKg,
    string OperationalStatus,
    string AvailabilityStatus,
    EquipmentAttributesDto? Attributes = null);

public sealed record DriverBookingSummaryDto(
    Guid BookingId,
    string BookingReference,
    string Status,
    string MheTypeName,
    string? AllocatedMheAssetNumber,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? CompletedAt);

public sealed record DriverProfileDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    string BadgeNumber,
    Guid FactoryId,
    string FactoryName,
    string AvailabilityStatus,
    bool IsOnline,
    double? CurrentLatitude,
    double? CurrentLongitude,
    DateTimeOffset? LastLocationAt,
    DateTimeOffset? LastHeartbeatAt,
    IReadOnlyList<string> QualifiedMheTypeCodes,
    DriverCheckedOutMheDto? AssignedMheAsset,
    BookingResponseDto? ActiveBooking,
    IReadOnlyList<DriverBookingSummaryDto> RecentAssignments);

public sealed record UpdateDriverAvailabilityRequestDto(
    string Status,
    double? Latitude,
    double? Longitude);

public sealed record IncomingBookingRequestDto(
    Guid BookingId,
    string BookingReference,
    Guid FactoryId,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal? RequiredCapacityKg,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    double ApproximateDistanceMeters,
    int NotifiedAtRadiusMeters,
    DateTimeOffset RequestedAtUtc,
    DateTimeOffset? OfferExpiresAtUtc);

public sealed record AcceptBookingResponseDto(
    Guid BookingId,
    string BookingReference,
    string Status,
    AllocatedMheSummaryDto AllocatedMheAsset,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    RouteSummaryDto? RouteToPickup,
    DateTimeOffset AcceptedAtUtc);

public sealed record RejectBookingRequestDto(string? Reason);

public sealed record BookingOfferClosedDto(
    Guid BookingId,
    string Reason);
