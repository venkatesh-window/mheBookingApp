using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class Factory : EntityBase
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Timezone { get; set; } = "UTC";
    public double CenterLatitude { get; set; }
    public double CenterLongitude { get; set; }
    public double GeofenceRadiusMeters { get; set; } = 1500.0;
    public string? GeofencePolygonGeoJson { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsPilot { get; set; } = false;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public FactoryDispatchConfig? DispatchConfig { get; set; }
    public ICollection<FactoryLocation> Locations { get; set; } = new List<FactoryLocation>();
    public ICollection<FactoryRoadNode> RoadNodes { get; set; } = new List<FactoryRoadNode>();
    public ICollection<FactoryRoadEdge> RoadEdges { get; set; } = new List<FactoryRoadEdge>();
    public ICollection<MheType> MheTypes { get; set; } = new List<MheType>();
    public ICollection<MheAsset> MheAssets { get; set; } = new List<MheAsset>();
    public ICollection<DriverFactoryAssignment> DriverAssignments { get; set; } = new List<DriverFactoryAssignment>();
    public ICollection<ProvisionedContext> ProvisionedContexts { get; set; } = new List<ProvisionedContext>();
    public ICollection<Booking> Bookings { get; set; } = new List<Booking>();
}

public sealed class FactoryDispatchConfig : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public int InitialRadiusMeters { get; set; } = 100;
    public int RadiusIncrementMeters { get; set; } = 100;
    public int ExpansionIntervalSeconds { get; set; } = 13;
    public int MaxRadiusMeters { get; set; } = 1000;
    public int ScheduledReleaseLeadMinutes { get; set; } = 15;
    public int ScheduledBookingGraceMinutes { get; set; } = 30;
    public int OtpTtlSeconds { get; set; } = 300;
    public int OtpMaxAttempts { get; set; } = 5;
    public int OtpResendCooldownSeconds { get; set; } = 30;
    public int OtpLockoutSeconds { get; set; } = 300;
    public double PickupGeofenceRadiusMeters { get; set; } = 35.0;
    public double DeliveryGeofenceRadiusMeters { get; set; } = 35.0;
    public double ArrivalMaxGpsAccuracyMeters { get; set; } = 30.0;
    public double ArrivalMaxGpsAgeSeconds { get; set; } = 30.0;
    public double DelayThresholdSeconds { get; set; } = 180.0;
    public double RouteDeviationThresholdMeters { get; set; } = 25.0;
    public int RouteDeviationConsecutivePoints { get; set; } = 3;
    public double StaleLocationThresholdSeconds { get; set; } = 30.0;
    public double DriverHeartbeatTtlSeconds { get; set; } = 120.0;
    public bool ReNotifyAfterRejection { get; set; } = false;
    public bool RequireEmployeeDeliveryConfirmation { get; set; } = false;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
}

public sealed class ProvisionedContext : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public ContextType ContextType { get; set; }
    public AdminRole? AdminRole { get; set; }
    public Guid? DriverId { get; set; }
    public string DeviceOrStationCode { get; set; } = string.Empty;
    public string TokenKeyId { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public bool IsRevoked { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public Driver? Driver { get; set; }
}

public sealed class FactoryLocation : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public LocationType LocationType { get; set; } = LocationType.Bay;
    public string ZoneName { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? LocalX { get; set; }
    public double? LocalY { get; set; }
    public bool IsPickupAllowed { get; set; } = true;
    public bool IsDropAllowed { get; set; } = true;
    public bool IsActive { get; set; } = true;

    public Factory Factory { get; set; } = null!;
}

public sealed class DataImportJob : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public ImportDatasetType DatasetType { get; set; }
    public ImportFormat Format { get; set; }
    public ImportJobStatus Status { get; set; }
    public int TotalRows { get; set; }
    public int AcceptedRows { get; set; }
    public int RejectedRows { get; set; }
    public string? ErrorSummaryJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }

    public Factory Factory { get; set; } = null!;
}
