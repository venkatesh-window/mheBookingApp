using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Routing;

public sealed record SnapOptions(
    double BaseMaxSnapDistanceMeters = 60.0,
    double MaxAccuracyPaddingMeters = 30.0,
    double NodeSnapToleranceMeters = 2.0,
    double? AccuracyMeters = null,
    double? HeadingDegrees = null,
    Guid? PreferredEdgeId = null,
    bool RequireOutgoingConnectivity = true);

public sealed record SnapEntryCandidate(
    Guid NodeId,
    double EntryDistanceMeters,
    Guid? EdgeId,
    bool IsForwardOnEdge,
    double ProjectedFractionT);

public sealed record RoadSnapResult(
    bool Succeeded,
    string? ErrorCode,
    string? ErrorMessage,
    Guid? PrimaryNodeId,
    Guid? MatchedEdgeId,
    double ProjectedLatitude,
    double ProjectedLongitude,
    double PerpendicularDistanceMeters,
    IReadOnlyList<SnapEntryCandidate> Candidates);

public interface IRoadNetworkSnapper
{
    RoadSnapResult SnapToNetwork(
        RoadGraph graph,
        double latitude,
        double longitude,
        MheRoutingConstraints constraints,
        SnapOptions? options = null);
}

/// <summary>
/// Associates raw GPS coordinates onto navigable, restriction-compliant road graph segments
/// using perpendicular tangent-plane projection, accuracy tolerance, heading alignment,
/// connectivity verification, and edge continuity hysteresis.
/// Note: Phase 7 adds multi-epoch Kalman filtering + HMM/Viterbi map matching behind the same boundary.
/// </summary>
public sealed class RoadNetworkSnapper : IRoadNetworkSnapper
{
    public RoadSnapResult SnapToNetwork(
        RoadGraph graph,
        double latitude,
        double longitude,
        MheRoutingConstraints constraints,
        SnapOptions? options = null)
    {
        options ??= new SnapOptions();

        if (!GeoMath.IsValidCoordinate(latitude, longitude))
        {
            return new RoadSnapResult(false, "INVALID_COORDINATES", "Coordinate values are outside valid bounds.", null, null, latitude, longitude, double.PositiveInfinity, []);
        }

        if (!graph.HasNavigableNetwork)
        {
            return new RoadSnapResult(false, "NO_VALID_ROUTE", "Factory road network has no active nodes or edges.", null, null, latitude, longitude, double.PositiveInfinity, []);
        }

        var accuracyPadding = options.AccuracyMeters.HasValue && options.AccuracyMeters.Value > 0
            ? Math.Min(options.AccuracyMeters.Value, options.MaxAccuracyPaddingMeters)
            : 0.0;
        var maxSnapRadius = options.BaseMaxSnapDistanceMeters + accuracyPadding;

        ScoredCandidate? bestConnected = null;
        ScoredCandidate? bestAny = null;
        var foundAnyEdgeInRadius = false;

        foreach (var edge in graph.Edges)
        {
            if (!graph.Nodes.TryGetValue(edge.StartNodeId, out var startNode)
                || !graph.Nodes.TryGetValue(edge.EndNodeId, out var endNode))
            {
                continue;
            }

            var proj = GeoMath.ProjectPointToSegment(
                latitude, longitude,
                startNode.Latitude, startNode.Longitude,
                endNode.Latitude, endNode.Longitude);

            if (proj.PerpendicularDistanceMeters > maxSnapRadius)
                continue;

            foundAnyEdgeInRadius = true;

            var directedForward = new DirectedRoadEdge(
                edge.Id, edge.FactoryId, edge.StartNodeId, edge.EndNodeId, edge.EdgeCode,
                edge.DistanceMeters, edge.RoadType, edge.IsOneWay, edge.RoadStatus,
                edge.IsRestrictedZone, edge.AllowedMheTypeCodes,
                edge.MaxWeightKg, edge.MaxHeightMeters, edge.MaxWidthMeters, edge.SpeedLimitMps);

            if (!constraints.CanTraverse(directedForward, startNode, endNode))
                continue;

            var hasConnectivity = !options.RequireOutgoingConnectivity
                || HasValidTraversalOption(graph, edge, startNode, endNode, constraints);

            var score = proj.PerpendicularDistanceMeters;

            // Edge continuity hysteresis to avoid erratic parallel-road flipping
            if (options.PreferredEdgeId.HasValue && options.PreferredEdgeId.Value == edge.Id)
            {
                score = Math.Max(0.0, score - 12.0);
            }

            // Direction-of-travel bearing alignment
            if (options.HeadingDegrees.HasValue && edge.DistanceMeters > 1.0)
            {
                var fwdBearing = GeoMath.ComputeBearingDegrees(startNode.Latitude, startNode.Longitude, endNode.Latitude, endNode.Longitude);
                var diffFwd = GeoMath.AngularDifferenceDegrees(options.HeadingDegrees.Value, fwdBearing);
                var minDiff = edge.IsOneWay
                    ? diffFwd
                    : Math.Min(diffFwd, GeoMath.AngularDifferenceDegrees(options.HeadingDegrees.Value, (fwdBearing + 180.0) % 360.0));

                if (minDiff > 75.0)
                {
                    score += 20.0;
                }
            }

            var cand = new ScoredCandidate(edge, startNode, endNode, proj, score);
            if (bestAny is null || score < bestAny.Score || (Math.Abs(score - bestAny.Score) < 0.01 && proj.PerpendicularDistanceMeters < bestAny.Proj.PerpendicularDistanceMeters))
            {
                bestAny = cand;
            }

            if (hasConnectivity && (bestConnected is null || score < bestConnected.Score || (Math.Abs(score - bestConnected.Score) < 0.01 && proj.PerpendicularDistanceMeters < bestConnected.Proj.PerpendicularDistanceMeters)))
            {
                bestConnected = cand;
            }
        }

        var best = bestConnected ?? bestAny;

        if (best is null)
        {
            var errCode = foundAnyEdgeInRadius ? "NO_VALID_ROUTE" : "OFF_ROAD_NETWORK";
            var msg = foundAnyEdgeInRadius
                ? "Nearby factory roads are closed, restricted, or incompatible with the assigned MHE."
                : $"Position ({latitude:F5}, {longitude:F5}) is beyond {maxSnapRadius:F0}m of any navigable factory road.";
            return new RoadSnapResult(false, errCode, msg, null, null, latitude, longitude, double.PositiveInfinity, []);
        }

        var chosenEdge = best.Edge;
        var chosenProj = best.Proj;
        var candidates = new List<SnapEntryCandidate>(2);

        // If extremely close to StartNode or EndNode directly, anchor cleanly to that node
        var distStart = GeoMath.HaversineMeters(chosenProj.ProjectedLatitude, chosenProj.ProjectedLongitude, best.StartNode.Latitude, best.StartNode.Longitude);
        var distEnd = GeoMath.HaversineMeters(chosenProj.ProjectedLatitude, chosenProj.ProjectedLongitude, best.EndNode.Latitude, best.EndNode.Longitude);

        Guid? directNodeId = null;
        if (distStart <= options.NodeSnapToleranceMeters)
        {
            directNodeId = chosenEdge.StartNodeId;
            candidates.Add(new SnapEntryCandidate(chosenEdge.StartNodeId, 0.0, chosenEdge.Id, true, 0.0));
        }
        else if (distEnd <= options.NodeSnapToleranceMeters)
        {
            directNodeId = chosenEdge.EndNodeId;
            candidates.Add(new SnapEntryCandidate(chosenEdge.EndNodeId, 0.0, chosenEdge.Id, true, 1.0));
        }
        else
        {
            if (options.RequireOutgoingConnectivity)
            {
                // Entering road network at Q along edge (Start -> End): can proceed forward to EndNode,
                // or backward to StartNode only if road is two-way
                candidates.Add(new SnapEntryCandidate(
                    chosenEdge.EndNodeId,
                    Math.Max(0.0, chosenEdge.DistanceMeters * (1.0 - chosenProj.FractionT)),
                    chosenEdge.Id,
                    true,
                    chosenProj.FractionT));

                if (!chosenEdge.IsOneWay)
                {
                    candidates.Add(new SnapEntryCandidate(
                        chosenEdge.StartNodeId,
                        Math.Max(0.0, chosenEdge.DistanceMeters * chosenProj.FractionT),
                        chosenEdge.Id,
                        false,
                        chosenProj.FractionT));
                }
            }
            else
            {
                // Exits to goal at Q along edge (Start -> End): can arrive from StartNode traveling forward,
                // or from EndNode traveling backward if two-way
                candidates.Add(new SnapEntryCandidate(
                    chosenEdge.StartNodeId,
                    Math.Max(0.0, chosenEdge.DistanceMeters * chosenProj.FractionT),
                    chosenEdge.Id,
                    true,
                    chosenProj.FractionT));

                if (!chosenEdge.IsOneWay)
                {
                    candidates.Add(new SnapEntryCandidate(
                        chosenEdge.EndNodeId,
                        Math.Max(0.0, chosenEdge.DistanceMeters * (1.0 - chosenProj.FractionT)),
                        chosenEdge.Id,
                        false,
                        chosenProj.FractionT));
                }
            }
        }

        return new RoadSnapResult(
            true,
            null,
            null,
            directNodeId,
            chosenEdge.Id,
            chosenProj.ProjectedLatitude,
            chosenProj.ProjectedLongitude,
            chosenProj.PerpendicularDistanceMeters,
            candidates);
    }

    private static bool HasValidTraversalOption(
        RoadGraph graph,
        RoadEdgeModel edge,
        RoadNodeModel startNode,
        RoadNodeModel endNode,
        MheRoutingConstraints constraints)
    {
        if (graph.Adjacency.TryGetValue(endNode.Id, out var fromEnd)
            && fromEnd.Any(e => graph.Nodes.TryGetValue(e.ToNodeId, out var nextNode) && constraints.CanTraverse(e, endNode, nextNode)))
        {
            return true;
        }

        if (!edge.IsOneWay
            && graph.Adjacency.TryGetValue(startNode.Id, out var fromStart)
            && fromStart.Any(e => graph.Nodes.TryGetValue(e.ToNodeId, out var nextNode) && constraints.CanTraverse(e, startNode, nextNode)))
        {
            return true;
        }

        return false;
    }

    private sealed record ScoredCandidate(
        RoadEdgeModel Edge,
        RoadNodeModel StartNode,
        RoadNodeModel EndNode,
        GeoMath.SegmentProjection Proj,
        double Score);
}
