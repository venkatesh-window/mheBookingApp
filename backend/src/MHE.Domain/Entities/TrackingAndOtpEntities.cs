using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class TrackingSession : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid DriverId { get; set; }
    public TrackingSessionStatus SessionStatus { get; set; } = TrackingSessionStatus.Active;
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAt { get; set; }
    public DateTimeOffset? LastPingAt { get; set; }
    public bool IsStale { get; set; }
    public int ConsecutiveDeviationCount { get; set; }
    public DateTimeOffset? LastDeviationEventAt { get; set; }
    public DateTimeOffset? LastDeviationConfirmedAt { get; set; }

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver Driver { get; set; } = null!;
    public ICollection<DriverLocation> Locations { get; set; } = new List<DriverLocation>();
}

public sealed class DriverLocation : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid DriverId { get; set; }
    public Guid? BookingId { get; set; }
    public Guid? TrackingSessionId { get; set; }
    public Guid? ClientPointId { get; set; }
    public double RawLatitude { get; set; }
    public double RawLongitude { get; set; }
    public double? FilteredLatitude { get; set; }
    public double? FilteredLongitude { get; set; }
    public double? MatchedLatitude { get; set; }
    public double? MatchedLongitude { get; set; }
    public Guid? MatchedEdgeId { get; set; }
    public double? KalmanVelocityXMps { get; set; }
    public double? KalmanVelocityYMps { get; set; }
    public double? MapMatchConfidence { get; set; }
    public string ProcessingMode { get; set; } = "RAW";
    public double? PipelineLatencyMs { get; set; }
    public double? AccuracyMeters { get; set; }
    public double? SpeedMps { get; set; }
    public double? HeadingDeg { get; set; }
    public bool IsOfflineSynced { get; set; }
    public DateTimeOffset ClientTimestampUtc { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public Driver Driver { get; set; } = null!;
    public Booking? Booking { get; set; }
    public TrackingSession? TrackingSession { get; set; }
    public FactoryRoadEdge? MatchedEdge { get; set; }
}

public sealed class Route : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public RouteLegType LegType { get; set; }
    public int RouteVersion { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public Guid? StartNodeId { get; set; }
    public Guid? DestinationNodeId { get; set; }
    public string NodeIdsJson { get; set; } = "[]";
    public string EdgeIdsJson { get; set; } = "[]";
    public string PolylineGeoJson { get; set; } = "[]";
    public double TotalDistanceMeters { get; set; }
    public double EstimatedDurationSeconds { get; set; }
    public string AlgorithmIdentifier { get; set; } = "ASTAR_HAVERSINE_V1";
    public string RouteStatus { get; set; } = "VALID";
    public DateTimeOffset CalculatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
}

public sealed class DeliveryOtp : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid? DriverId { get; set; }
    public string OtpSalt { get; set; } = string.Empty;
    public string OtpHash { get; set; } = string.Empty;
    public int GenerationSequence { get; set; } = 1;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CooldownUntil { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? SupersededAt { get; set; }
    public bool IsLocked { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver? Driver { get; set; }
}

public sealed class DeliveryVerification : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public VerificationStage VerificationStage { get; set; }
    public Guid? VerifiedByDriverId { get; set; }
    public string ConfirmedByActor { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTimeOffset VerifiedAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver? VerifiedByDriver { get; set; }
}

public sealed class DelayReport : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public DelayReportSource SourceType { get; set; }
    public string ReporterActorId { get; set; } = string.Empty;
    public DelayReportCategory Category { get; set; }
    public string Description { get; set; } = string.Empty;
    public double? ExpectedEtaSeconds { get; set; }
    public double? ActualDelaySeconds { get; set; }
    public bool DispatcherNotified { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
}

public sealed class RouteDeviationEvent : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid DriverId { get; set; }
    public RouteDeviationEventType EventType { get; set; }
    public double DeviationDistanceMeters { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public Guid? MatchedEdgeId { get; set; }
    public bool DispatcherNotified { get; set; }
    public DateTimeOffset DetectedAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver Driver { get; set; } = null!;
    public FactoryRoadEdge? MatchedEdge { get; set; }
}

public sealed class Notification : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid? BookingId { get; set; }
    public string TargetChannel { get; set; } = string.Empty;
    public string TargetRecipientId { get; set; } = string.Empty;
    public string EventName { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public bool IsDelivered { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeliveredAt { get; set; }

    public Factory Factory { get; set; } = null!;
    public Booking? Booking { get; set; }
}

public sealed class AuditLog : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public ActorType ActorType { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Outcome { get; set; } = "SUCCESS";
    public string? MetadataJson { get; set; }
    public string? CorrelationId { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
}

public sealed class IdempotencyRecord : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string OperationName { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public int ResponseStatusCode { get; set; }
    public string ResponseBodyJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAt { get; set; }

    public Factory Factory { get; set; } = null!;
}
