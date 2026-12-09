namespace MHE.Application.DTOs;

public sealed record CalculateRouteRequestDto(
    string? LegType = null,
    string? OptimizationMode = null,
    double? OriginLatitude = null,
    double? OriginLongitude = null,
    double? DestinationLatitude = null,
    double? DestinationLongitude = null,
    Guid? StartNodeId = null,
    Guid? DestinationNodeId = null);

public sealed record RouteDetailsDto(
    Guid RouteId,
    Guid FactoryId,
    Guid BookingId,
    string LegType,
    int RouteVersion,
    Guid? StartNodeId,
    Guid? DestinationNodeId,
    IReadOnlyList<Guid> NodeIds,
    IReadOnlyList<Guid> EdgeIds,
    IReadOnlyList<double[]> Polyline,
    double TotalDistanceMeters,
    double EstimatedDurationSeconds,
    DateTimeOffset CalculatedAtUtc,
    string AlgorithmIdentifier,
    string RouteStatus,
    bool IsAvailable,
    string? UnavailableReason);

public sealed record RouteDeviationDetectedDto(
    Guid BookingId,
    Guid FactoryId,
    Guid DriverId,
    string EventType,
    double DeviationDistanceMeters,
    double Latitude,
    double Longitude,
    Guid? MatchedEdgeId,
    bool RouteRecalculated,
    RouteSummaryDto? NewRoute,
    DateTimeOffset DetectedAtUtc);

public sealed record RouteUpdatedEventDto(
    Guid BookingId,
    Guid FactoryId,
    RouteDetailsDto Route,
    string TriggerReason,
    DateTimeOffset OccurredAtUtc);

public sealed record DriverLocationHistoryItemDto(
    Guid LocationId,
    Guid? ClientPointId,
    double Latitude,
    double Longitude,
    Guid? MatchedEdgeId,
    double? AccuracyMeters,
    double? SpeedMps,
    double? HeadingDeg,
    bool IsOfflineSynced,
    DateTimeOffset ClientTimestampUtc,
    DateTimeOffset ReceivedAtUtc,
    double? RawLatitude = null,
    double? RawLongitude = null,
    double? FilteredLatitude = null,
    double? FilteredLongitude = null,
    double? MatchedLatitude = null,
    double? MatchedLongitude = null,
    double? MapMatchConfidence = null,
    string ProcessingMode = "RAW");
