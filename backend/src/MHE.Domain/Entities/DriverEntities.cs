using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class Driver : EntityBase
{
    public string DriverCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string BadgeNumber { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<DriverFactoryAssignment> FactoryAssignments { get; set; } = new List<DriverFactoryAssignment>();
    public ICollection<DriverAvailability> Availabilities { get; set; } = new List<DriverAvailability>();
    public ICollection<DriverQualification> Qualifications { get; set; } = new List<DriverQualification>();
    public ICollection<ProvisionedContext> ProvisionedContexts { get; set; } = new List<ProvisionedContext>();
}

public sealed class DriverFactoryAssignment : EntityBase, IFactoryOwnedEntity
{
    public Guid DriverId { get; set; }
    public Guid FactoryId { get; set; }
    public bool IsPrimary { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;

    public Driver Driver { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
}

public sealed class DriverAvailability : EntityBase, IFactoryOwnedEntity
{
    public Guid DriverId { get; set; }
    public Guid FactoryId { get; set; }
    public DriverAvailabilityStatus Status { get; set; } = DriverAvailabilityStatus.Offline;
    public bool IsOnline { get; set; }
    public Guid? CurrentMheAssetId { get; set; }
    public Guid? CurrentBookingId { get; set; }
    public double? CurrentLatitude { get; set; }
    public double? CurrentLongitude { get; set; }
    public DateTimeOffset? LastLocationAt { get; set; }
    public DateTimeOffset? LastHeartbeatAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Driver Driver { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public MheAsset? CurrentMheAsset { get; set; }
}

public sealed class DriverQualification : EntityBase, IFactoryOwnedEntity
{
    public Guid DriverId { get; set; }
    public Guid FactoryId { get; set; }
    public Guid MheTypeId { get; set; }
    public string CertificationCode { get; set; } = string.Empty;
    public DateTimeOffset ValidFrom { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ValidUntil { get; set; }
    public bool IsActive { get; set; } = true;

    public Driver Driver { get; set; } = null!;
    public Factory Factory { get; set; } = null!;
    public MheType MheType { get; set; } = null!;
}
