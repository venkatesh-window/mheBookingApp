namespace MHE.Application.DTOs;

public sealed record RecordLocationRequestDto(
    Guid PointId,
    Guid? BookingId,
    double Latitude,
    double Longitude,
    double? AccuracyMeters,
    double? SpeedMps,
    double? HeadingDeg,
    DateTimeOffset ClientTimestampUtc);

public sealed record BatchLocationSyncRequestDto(
    IReadOnlyList<RecordLocationRequestDto> Points);

public sealed record BatchLocationSyncResponseDto(
    int AcceptedCount,
    int DuplicateCount,
    int RejectedCount,
    DateTimeOffset? LatestAcceptedTimestampUtc);

public sealed record DriverLocationUpdatedDto(
    Guid BookingId,
    Guid DriverId,
    double Latitude,
    double Longitude,
    Guid? MatchedEdgeId,
    double? RemainingDistanceMeters,
    double? EtaSeconds,
    DateTimeOffset LastUpdatedAtUtc,
    bool IsStale,
    string ConnectivityStatus,
    double? AccuracyMeters = null,
    double? SpeedMps = null,
    double? HeadingDeg = null,
    DateTimeOffset? EstimatedArrivalAtUtc = null,
    string EtaStatus = "UNAVAILABLE",
    string EtaConfidence = "UNAVAILABLE",
    Guid? ActiveRouteId = null,
    double? RawLatitude = null,
    double? RawLongitude = null,
    double? FilteredLatitude = null,
    double? FilteredLongitude = null,
    double? MatchedLatitude = null,
    double? MatchedLongitude = null,
    double? MapMatchConfidence = null,
    string ProcessingMode = "RAW");

public sealed record TrackingSnapshotDto(
    Guid BookingId,
    Guid DriverId,
    string BookingStatus,
    double? DriverLatitude,
    double? DriverLongitude,
    DateTimeOffset? LastLocationAtUtc,
    bool IsStale,
    string ConnectivityStatus,
    RouteSummaryDto? ActiveRoute,
    double? AccuracyMeters = null,
    double? SpeedMps = null,
    double? HeadingDeg = null,
    double? RemainingDistanceMeters = null,
    double? EtaSeconds = null,
    DateTimeOffset? EstimatedArrivalAtUtc = null,
    string EtaStatus = "UNAVAILABLE",
    string EtaConfidence = "UNAVAILABLE",
    Guid? MatchedEdgeId = null,
    int ConsecutiveDeviationCount = 0,
    double? RawLatitude = null,
    double? RawLongitude = null,
    double? FilteredLatitude = null,
    double? FilteredLongitude = null,
    double? MatchedLatitude = null,
    double? MatchedLongitude = null,
    double? MapMatchConfidence = null,
    string ProcessingMode = "RAW");
