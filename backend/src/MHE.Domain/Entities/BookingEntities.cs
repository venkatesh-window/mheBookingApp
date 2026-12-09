using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class Booking : EntityBase, IFactoryOwnedEntity
{
    public string BookingReference { get; set; } = string.Empty;
    public Guid FactoryId { get; set; }
    public Guid MheTypeId { get; set; }
    public decimal? RequiredCapacityKg { get; set; }
    public Guid? AllocatedMheAssetId { get; set; }
    public Guid? AssignedDriverId { get; set; }
    public Guid? ProvisionedContextId { get; set; }
    public string RequestedStationLabel { get; set; } = string.Empty;
    public BookingType BookingType { get; set; } = BookingType.Immediate;
    public BookingStatus Status { get; set; } = BookingStatus.Created;
    public bool IsScheduled { get; set; }
    public DateTimeOffset? ScheduledStartAt { get; set; }
    public int EstimatedDurationMinutes { get; set; } = 30;
    public DateTimeOffset? ScheduledReleaseAt { get; set; }
    public int DispatchAttemptNumber { get; set; } = 1;
    public int CurrentSearchRadiusMeters { get; set; }
    public DateTimeOffset? DispatchStartedAt { get; set; }
    public DateTimeOffset? NextRadiusExpansionAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? ArrivedAtPickupAt { get; set; }
    public DateTimeOffset? PickupVerifiedAt { get; set; }
    public DateTimeOffset? ArrivedAtDestinationAt { get; set; }
    public DateTimeOffset? DriverDeliverySubmittedAt { get; set; }
    public DateTimeOffset? DeliveryConfirmedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public MheType MheType { get; set; } = null!;
    public MheAsset? AllocatedMheAsset { get; set; }
    public Driver? AssignedDriver { get; set; }
    public ProvisionedContext? ProvisionedContext { get; set; }
    public ICollection<BookingLocation> Locations { get; set; } = new List<BookingLocation>();
    public ICollection<BookingAssignment> Assignments { get; set; } = new List<BookingAssignment>();
    public ICollection<BookingStatusHistory> StatusHistory { get; set; } = new List<BookingStatusHistory>();
    public ICollection<BookingDriverNotification> DriverNotifications { get; set; } = new List<BookingDriverNotification>();
    public ICollection<TrackingSession> TrackingSessions { get; set; } = new List<TrackingSession>();
    public ICollection<Route> Routes { get; set; } = new List<Route>();
    public ICollection<DeliveryOtp> DeliveryOtps { get; set; } = new List<DeliveryOtp>();
    public ICollection<DeliveryVerification> DeliveryVerifications { get; set; } = new List<DeliveryVerification>();
    public ICollection<DelayReport> DelayReports { get; set; } = new List<DelayReport>();
    public ICollection<RouteDeviationEvent> RouteDeviationEvents { get; set; } = new List<RouteDeviationEvent>();
}

public sealed class BookingLocation : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public BookingLocationRole Role { get; set; }
    public Guid? FactoryLocationId { get; set; }
    public string Label { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public Guid? SnappedNodeId { get; set; }

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public FactoryLocation? FactoryLocation { get; set; }
    public FactoryRoadNode? SnappedNode { get; set; }
}

public sealed class BookingAssignment : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid DriverId { get; set; }
    public Guid MheAssetId { get; set; }
    public AssignmentStatus AssignmentStatus { get; set; } = AssignmentStatus.Active;
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReleasedAt { get; set; }

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver Driver { get; set; } = null!;
    public MheAsset MheAsset { get; set; } = null!;
}

public sealed class BookingStatusHistory : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public BookingStatus? PreviousStatus { get; set; }
    public BookingStatus NewStatus { get; set; }
    public ActorType ActorType { get; set; }
    public string ActorId { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
}

public sealed class BookingDriverNotification : EntityBase, IFactoryOwnedEntity
{
    public Guid BookingId { get; set; }
    public Guid FactoryId { get; set; }
    public int DispatchAttemptNumber { get; set; }
    public Guid DriverId { get; set; }
    public int NotifiedAtRadiusMeters { get; set; }
    public double DistanceMeters { get; set; }
    public DriverNotificationResponseStatus ResponseStatus { get; set; } = DriverNotificationResponseStatus.Pending;
    public string? RejectionReason { get; set; }
    public DateTimeOffset NotifiedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RespondedAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }

    public Booking Booking { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public Driver Driver { get; set; } = null!;
}
