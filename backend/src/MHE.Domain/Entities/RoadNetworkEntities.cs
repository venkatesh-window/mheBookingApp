using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class FactoryRoadNode : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public string NodeCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public RoadNodeType NodeType { get; set; } = RoadNodeType.Intersection;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? LocalX { get; set; }
    public double? LocalY { get; set; }
    public bool IsRestrictedZone { get; set; }
    public bool IsActive { get; set; } = true;

    public Factory Factory { get; set; } = null!;
    public ICollection<FactoryRoadEdge> OutgoingEdges { get; set; } = new List<FactoryRoadEdge>();
    public ICollection<FactoryRoadEdge> IncomingEdges { get; set; } = new List<FactoryRoadEdge>();
}

public sealed class FactoryRoadEdge : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid StartNodeId { get; set; }
    public Guid EndNodeId { get; set; }
    public string EdgeCode { get; set; } = string.Empty;
    public double DistanceMeters { get; set; }
    public RoadType RoadType { get; set; } = RoadType.MainAisle;
    public bool IsOneWay { get; set; }
    public RoadStatus RoadStatus { get; set; } = RoadStatus.Open;
    public bool IsRestrictedZone { get; set; }
    public string? AllowedMheTypeCodesJson { get; set; }
    public double? MaxWeightKg { get; set; }
    public double? MaxHeightMeters { get; set; }
    public double? MaxWidthMeters { get; set; }
    public double SpeedLimitMps { get; set; } = 3.5;

    public Factory Factory { get; set; } = null!;
    public FactoryRoadNode StartNode { get; set; } = null!;
    public FactoryRoadNode EndNode { get; set; } = null!;
}
