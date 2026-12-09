using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Routing;

public static class RoadGraphBuilder
{
    internal sealed record BuiltComponents(
        IReadOnlyDictionary<Guid, RoadNodeModel> Nodes,
        IReadOnlyList<RoadEdgeModel> Edges,
        IReadOnlyDictionary<Guid, IReadOnlyList<DirectedRoadEdge>> Adjacency,
        RoadGraphBuildStats Stats,
        double MaxSpeedLimitMps);

    public static RoadGraph Build(
        Guid factoryId,
        IEnumerable<RoadNodeModel> rawNodes,
        IEnumerable<RoadEdgeModel> rawEdges)
    {
        var components = BuildNormalizedComponents(factoryId, rawNodes, rawEdges);
        return new RoadGraph(
            factoryId,
            components.Nodes,
            components.Edges,
            components.Adjacency,
            components.Stats,
            components.MaxSpeedLimitMps);
    }

    internal static BuiltComponents BuildNormalizedComponents(
        Guid factoryId,
        IEnumerable<RoadNodeModel> rawNodes,
        IEnumerable<RoadEdgeModel> rawEdges)
    {
        var nodeList = rawNodes as IReadOnlyCollection<RoadNodeModel> ?? rawNodes.ToList();
        var edgeList = rawEdges as IReadOnlyCollection<RoadEdgeModel> ?? rawEdges.ToList();

        var validNodes = new Dictionary<Guid, RoadNodeModel>();
        foreach (var n in nodeList)
        {
            if (n.FactoryId != factoryId || !n.IsActive)
                continue;

            if (!GeoMath.IsValidCoordinate(n.Latitude, n.Longitude))
                continue;

            validNodes[n.Id] = n;
        }

        var ignoredOrInvalid = 0;
        var duplicates = 0;

        // Deduplicate duplicate edge definitions (by normalized directed signature + restrictions)
        // keeping the shortest valid OPEN edge if duplicated.
        var dedupedEdges = new Dictionary<string, RoadEdgeModel>(StringComparer.OrdinalIgnoreCase);

        foreach (var e in edgeList)
        {
            if (e.FactoryId != factoryId
                || e.StartNodeId == e.EndNodeId
                || e.DistanceMeters <= 0
                || !double.IsFinite(e.DistanceMeters)
                || e.SpeedLimitMps <= 0
                || !double.IsFinite(e.SpeedLimitMps)
                || !validNodes.ContainsKey(e.StartNodeId)
                || !validNodes.ContainsKey(e.EndNodeId))
            {
                ignoredOrInvalid++;
                continue;
            }

            var allowedSig = e.AllowedMheTypeCodes.Count == 0
                ? string.Empty
                : string.Join(",", e.AllowedMheTypeCodes.OrderBy(c => c, StringComparer.OrdinalIgnoreCase));

            var a = e.IsOneWay ? e.StartNodeId : (e.StartNodeId.CompareTo(e.EndNodeId) <= 0 ? e.StartNodeId : e.EndNodeId);
            var b = e.IsOneWay ? e.EndNodeId : (e.StartNodeId.CompareTo(e.EndNodeId) <= 0 ? e.EndNodeId : e.StartNodeId);
            var sig = $"{a}:{b}:{e.IsOneWay}:{e.RoadStatus}:{e.IsRestrictedZone}:{allowedSig}:{e.MaxWeightKg}:{e.MaxHeightMeters}:{e.MaxWidthMeters}";

            if (dedupedEdges.TryGetValue(sig, out var existing))
            {
                duplicates++;
                if (e.DistanceMeters < existing.DistanceMeters)
                {
                    dedupedEdges[sig] = e;
                }
            }
            else
            {
                dedupedEdges[sig] = e;
            }
        }

        var validEdges = dedupedEdges.Values.ToList();
        var adjMutable = new Dictionary<Guid, List<DirectedRoadEdge>>();
        double maxSpeed = 1.0;

        foreach (var nodeId in validNodes.Keys)
        {
            adjMutable[nodeId] = new List<DirectedRoadEdge>();
        }

        foreach (var edge in validEdges)
        {
            if (edge.RoadStatus == RoadStatus.Open && edge.SpeedLimitMps > maxSpeed)
            {
                maxSpeed = edge.SpeedLimitMps;
            }

            adjMutable[edge.StartNodeId].Add(new DirectedRoadEdge(
                edge.Id,
                edge.FactoryId,
                edge.StartNodeId,
                edge.EndNodeId,
                edge.EdgeCode,
                edge.DistanceMeters,
                edge.RoadType,
                edge.IsOneWay,
                edge.RoadStatus,
                edge.IsRestrictedZone,
                edge.AllowedMheTypeCodes,
                edge.MaxWeightKg,
                edge.MaxHeightMeters,
                edge.MaxWidthMeters,
                edge.SpeedLimitMps));

            if (!edge.IsOneWay)
            {
                adjMutable[edge.EndNodeId].Add(new DirectedRoadEdge(
                    edge.Id,
                    edge.FactoryId,
                    edge.EndNodeId,
                    edge.StartNodeId,
                    edge.EdgeCode,
                    edge.DistanceMeters,
                    edge.RoadType,
                    edge.IsOneWay,
                    edge.RoadStatus,
                    edge.IsRestrictedZone,
                    edge.AllowedMheTypeCodes,
                    edge.MaxWeightKg,
                    edge.MaxHeightMeters,
                    edge.MaxWidthMeters,
                    edge.SpeedLimitMps));
            }
        }

        var readonlyAdj = adjMutable.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<DirectedRoadEdge>)kv.Value);

        var stats = new RoadGraphBuildStats(
            nodeList.Count,
            validNodes.Count,
            edgeList.Count,
            validEdges.Count,
            ignoredOrInvalid,
            duplicates);

        return new BuiltComponents(validNodes, validEdges, readonlyAdj, stats, maxSpeed);
    }
}
