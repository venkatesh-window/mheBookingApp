using MHE.Domain.Enums;

namespace MHE.Domain.Routing;

public sealed record RoadNodeModel(
    Guid Id,
    Guid FactoryId,
    string NodeCode,
    string Name,
    RoadNodeType NodeType,
    double Latitude,
    double Longitude,
    bool IsRestrictedZone,
    bool IsActive);

public sealed record RoadEdgeModel(
    Guid Id,
    Guid FactoryId,
    Guid StartNodeId,
    Guid EndNodeId,
    string EdgeCode,
    double DistanceMeters,
    RoadType RoadType,
    bool IsOneWay,
    RoadStatus RoadStatus,
    bool IsRestrictedZone,
    IReadOnlyCollection<string> AllowedMheTypeCodes,
    double? MaxWeightKg,
    double? MaxHeightMeters,
    double? MaxWidthMeters,
    double SpeedLimitMps);

public sealed record DirectedRoadEdge(
    Guid EdgeId,
    Guid FactoryId,
    Guid FromNodeId,
    Guid ToNodeId,
    string EdgeCode,
    double DistanceMeters,
    RoadType RoadType,
    bool IsOneWay,
    RoadStatus RoadStatus,
    bool IsRestrictedZone,
    IReadOnlyCollection<string> AllowedMheTypeCodes,
    double? MaxWeightKg,
    double? MaxHeightMeters,
    double? MaxWidthMeters,
    double SpeedLimitMps);

public sealed record RoadGraphBuildStats(
    int RawNodeCount,
    int ActiveNodeCount,
    int RawEdgeCount,
    int ValidUniqueEdgeCount,
    int IgnoredOrInvalidEdgeCount,
    int DuplicateEdgeCount);

public sealed class RoadGraph
{
    public Guid FactoryId { get; }
    public IReadOnlyDictionary<Guid, RoadNodeModel> Nodes { get; }
    public IReadOnlyList<RoadEdgeModel> Edges { get; }
    public IReadOnlyDictionary<Guid, IReadOnlyList<DirectedRoadEdge>> Adjacency { get; }
    public RoadGraphBuildStats Stats { get; }
    public double MaxSpeedLimitMps { get; }

    public RoadGraph(
        Guid factoryId,
        IReadOnlyDictionary<Guid, RoadNodeModel> nodes,
        IReadOnlyList<RoadEdgeModel> edges)
    {
        var built = RoadGraphBuilder.BuildNormalizedComponents(factoryId, nodes.Values, edges);
        FactoryId = factoryId;
        Nodes = built.Nodes;
        Edges = built.Edges;
        Adjacency = built.Adjacency;
        Stats = built.Stats;
        MaxSpeedLimitMps = built.MaxSpeedLimitMps;
    }

    internal RoadGraph(
        Guid factoryId,
        IReadOnlyDictionary<Guid, RoadNodeModel> nodes,
        IReadOnlyList<RoadEdgeModel> edges,
        IReadOnlyDictionary<Guid, IReadOnlyList<DirectedRoadEdge>> adjacency,
        RoadGraphBuildStats stats,
        double maxSpeedLimitMps)
    {
        FactoryId = factoryId;
        Nodes = nodes;
        Edges = edges;
        Adjacency = adjacency;
        Stats = stats;
        MaxSpeedLimitMps = maxSpeedLimitMps;
    }

    public bool HasNavigableNetwork => Nodes.Count > 0 && Edges.Count > 0;
}

public sealed record MheRoutingConstraints(
    string? MheTypeCode,
    double? WeightKg = null,
    double? HeightMeters = null,
    double? WidthMeters = null,
    double MheDefaultSpeedMps = 3.0)
{
    public bool CanTraverse(DirectedRoadEdge edge, RoadNodeModel fromNode, RoadNodeModel toNode)
    {
        if (!fromNode.IsActive || !toNode.IsActive)
            return false;

        if (edge.RoadStatus != RoadStatus.Open)
            return false;

        if (edge.IsRestrictedZone || fromNode.IsRestrictedZone || toNode.IsRestrictedZone)
            return false;

        if (edge.AllowedMheTypeCodes.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(MheTypeCode))
                return false;

            var permitted = false;
            foreach (var code in edge.AllowedMheTypeCodes)
            {
                if (string.Equals(code, MheTypeCode, StringComparison.OrdinalIgnoreCase))
                {
                    permitted = true;
                    break;
                }
            }

            if (!permitted)
                return false;
        }

        if (edge.RoadType == RoadType.RestrictedCorridor && edge.AllowedMheTypeCodes.Count == 0)
            return false;

        if (edge.MaxWeightKg.HasValue && WeightKg.HasValue && WeightKg.Value > edge.MaxWeightKg.Value)
            return false;

        if (edge.MaxHeightMeters.HasValue && HeightMeters.HasValue && HeightMeters.Value > edge.MaxHeightMeters.Value)
            return false;

        if (edge.MaxWidthMeters.HasValue && WidthMeters.HasValue && WidthMeters.Value > edge.MaxWidthMeters.Value)
            return false;

        return true;
    }
}

public sealed record RouteRequest(
    Guid FactoryId,
    double OriginLatitude,
    double OriginLongitude,
    double DestinationLatitude,
    double DestinationLongitude,
    string? MheTypeCode,
    double? AssetWeightKg = null,
    double? AssetHeightMeters = null,
    double? AssetWidthMeters = null,
    RouteOptimizationMode OptimizationMode = RouteOptimizationMode.ShortestDistance,
    Guid? PreferredStartEdgeId = null,
    double? DriverHeadingDeg = null,
    double? DriverAccuracyMeters = null,
    double? MheDefaultSpeedMps = null,
    Guid? ExplicitStartNodeId = null,
    Guid? ExplicitDestinationNodeId = null);

public sealed record CalculatedRoute(
    RouteLegType LegType,
    IReadOnlyList<Guid> NodeIds,
    IReadOnlyList<Guid> EdgeIds,
    IReadOnlyList<double[]> PolylineCoordinates,
    double TotalDistanceMeters,
    double EstimatedDurationSeconds,
    Guid? StartNodeId = null,
    Guid? DestinationNodeId = null,
    string AlgorithmIdentifier = "ASTAR_HAVERSINE_V1",
    string RouteStatus = "VALID",
    DateTimeOffset? CalculatedAtUtc = null);
