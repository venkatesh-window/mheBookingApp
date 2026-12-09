using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class MheType : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal MinCapacityKg { get; set; }
    public decimal MaxCapacityKg { get; set; }
    public double DefaultSpeedMps { get; set; } = 2.8;
    public string IconKey { get; set; } = "forklift";
    public string? SpecsJson { get; set; }
    public bool IsActive { get; set; } = true;

    public Factory Factory { get; set; } = null!;
    public ICollection<MheAsset> Assets { get; set; } = new List<MheAsset>();
    public ICollection<DriverQualification> DriverQualifications { get; set; } = new List<DriverQualification>();
}

public sealed class MheAsset : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid MheTypeId { get; set; }
    public string AssetNumber { get; set; } = string.Empty;
    public decimal CapacityKg { get; set; }
    public MheOperationalStatus OperationalStatus { get; set; } = MheOperationalStatus.Operational;
    public MheAvailabilityStatus AvailabilityStatus { get; set; } = MheAvailabilityStatus.Available;
    public Guid? CurrentBookingId { get; set; }
    public Guid? HomeLocationId { get; set; }
    public double? LastLatitude { get; set; }
    public double? LastLongitude { get; set; }
    public string? AttributesJson { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public MheType MheType { get; set; } = null!;
    public FactoryLocation? HomeLocation { get; set; }
}
