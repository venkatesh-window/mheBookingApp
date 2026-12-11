using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Routing;

public interface IAStarRoutingEngine
{
    Result<CalculatedRoute> FindShortestRoute(
        RoadGraph graph,
        RouteRequest request,
        RouteLegType legType,
        DateTimeOffset utcNow);
}

/// <summary>
/// Pure from-scratch A* shortest-path engine operating strictly on directed,
/// restriction-filtered factory road graphs using an indexed PriorityQueue
/// and admissible Haversine heuristics: f(n) = g(n) + h(n).
/// Never fabricates straight-line fallback paths when no valid route exists.
/// </summary>
public sealed class AStarRoutingEngine : IAStarRoutingEngine
{
    private const string AlgorithmId = "ASTAR_HAVERSINE_V1";
    private readonly IRoadNetworkSnapper _snapper;

    public AStarRoutingEngine() : this(new RoadNetworkSnapper()) { }

    public AStarRoutingEngine(IRoadNetworkSnapper snapper)
    {
        _snapper = snapper;
    }

    public Result<CalculatedRoute> FindShortestRoute(
        RoadGraph graph,
        RouteRequest request,
        RouteLegType legType,
        DateTimeOffset utcNow)
    {
        if (!GeoMath.IsValidCoordinate(request.OriginLatitude, request.OriginLongitude)
            || !GeoMath.IsValidCoordinate(request.DestinationLatitude, request.DestinationLongitude))
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                "Origin or destination coordinates are outside valid WGS84 bounds.",
                422));
        }

        if (!graph.HasNavigableNetwork)
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                "Factory road network dataset is empty or contains no navigable edges.",
                422));
        }

        var mheSpeed = request.MheDefaultSpeedMps is > 0 ? request.MheDefaultSpeedMps.Value : 3.0;
        var constraints = new MheRoutingConstraints(
            request.MheTypeCode,
            request.AssetWeightKg,
            request.AssetHeightMeters,
            request.AssetWidthMeters,
            mheSpeed);

        RoadSnapResult originSnap;
        if (request.ExplicitStartNodeId.HasValue)
        {
            if (!graph.Nodes.TryGetValue(request.ExplicitStartNodeId.Value, out var explicitStart)
                || explicitStart.IsRestrictedZone)
            {
                return Result.Failure<CalculatedRoute>(new DomainError(
                    "NO_VALID_ROUTE",
                    "Requested start road node does not exist, is inactive, or is in a restricted zone.",
                    422));
            }
            originSnap = new RoadSnapResult(
                true, null, null, explicitStart.Id, null,
                explicitStart.Latitude, explicitStart.Longitude, 0.0,
                [new SnapEntryCandidate(explicitStart.Id, 0.0, null, true, 0.0)]);
        }
        else
        {
            originSnap = _snapper.SnapToNetwork(
                graph,
                request.OriginLatitude,
                request.OriginLongitude,
                constraints,
                new SnapOptions(
                    AccuracyMeters: request.DriverAccuracyMeters,
                    HeadingDegrees: request.DriverHeadingDeg,
                    PreferredEdgeId: request.PreferredStartEdgeId,
                    RequireOutgoingConnectivity: true));
        }

        if (!originSnap.Succeeded || originSnap.Candidates.Count == 0)
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                originSnap.ErrorMessage ?? "Origin cannot be associated with any valid factory road.",
                422));
        }

        RoadSnapResult goalSnap;
        if (request.ExplicitDestinationNodeId.HasValue)
        {
            if (!graph.Nodes.TryGetValue(request.ExplicitDestinationNodeId.Value, out var explicitGoal)
                || explicitGoal.IsRestrictedZone)
            {
                return Result.Failure<CalculatedRoute>(new DomainError(
                    "NO_VALID_ROUTE",
                    "Requested destination road node does not exist, is inactive, or is in a restricted zone.",
                    422));
            }
            goalSnap = new RoadSnapResult(
                true, null, null, explicitGoal.Id, null,
                explicitGoal.Latitude, explicitGoal.Longitude, 0.0,
                [new SnapEntryCandidate(explicitGoal.Id, 0.0, null, true, 0.0)]);
        }
        else
        {
            goalSnap = _snapper.SnapToNetwork(
                graph,
                request.DestinationLatitude,
                request.DestinationLongitude,
                constraints,
                new SnapOptions(RequireOutgoingConnectivity: false));
        }

        if (!goalSnap.Succeeded || goalSnap.Candidates.Count == 0)
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                goalSnap.ErrorMessage ?? "Destination cannot be associated with any valid factory road.",
                422));
        }

        var goalLat = goalSnap.ProjectedLatitude;
        var goalLon = goalSnap.ProjectedLongitude;
        var algId = request.OptimizationMode == RouteOptimizationMode.FastestTime
            ? "ASTAR_TRAVEL_TIME_V1"
            : AlgorithmId;

        // Trivial case: same exact road node
        if (originSnap.PrimaryNodeId.HasValue && goalSnap.PrimaryNodeId.HasValue
            && originSnap.PrimaryNodeId.Value == goalSnap.PrimaryNodeId.Value)
        {
            var sameNode = graph.Nodes[originSnap.PrimaryNodeId.Value];
            var microDist = Math.Round(GeoMath.HaversineMeters(originSnap.ProjectedLatitude, originSnap.ProjectedLongitude, goalLat, goalLon), 2);
            var polyPts = microDist > 0.5
                ? new List<double[]> { new[] { originSnap.ProjectedLatitude, originSnap.ProjectedLongitude }, new[] { goalLat, goalLon } }
                : new List<double[]> { new[] { sameNode.Latitude, sameNode.Longitude }, new[] { sameNode.Latitude, sameNode.Longitude } };
            return Result.Success(new CalculatedRoute(
                legType,
                [sameNode.Id],
                Array.Empty<Guid>(),
                polyPts,
                microDist,
                microDist > 0.5 ? Math.Round(microDist / mheSpeed, 1) : 0.0,
                sameNode.Id,
                sameNode.Id,
                algId,
                "VALID",
                utcNow));
        }

        // Check direct same-edge subsegment path if origin & goal both snapped onto the exact same edge
        double bestDirectCost = double.PositiveInfinity;
        CalculatedRoute? directSameEdgeRoute = TryBuildSameEdgeRoute(graph, request, legType, constraints, originSnap, goalSnap, algId, utcNow, ref bestDirectCost);

        // Build lookup for goal exit nodes -> virtual goal vertex
        var goalExits = new Dictionary<Guid, SnapEntryCandidate>();
        foreach (var g in goalSnap.Candidates)
        {
            if (!goalExits.TryGetValue(g.NodeId, out var existing) || g.EntryDistanceMeters < existing.EntryDistanceMeters)
            {
                goalExits[g.NodeId] = g;
            }
        }

        var maxSpeedMps = Math.Max(graph.MaxSpeedLimitMps, constraints.MheDefaultSpeedMps);
        var virtualGoalId = Guid.Empty;

        var openSet = new PriorityQueue<Guid, double>();
        var closedSet = new HashSet<Guid>();
        var gScore = new Dictionary<Guid, double>();
        var cameFrom = new Dictionary<Guid, (Guid PrevNodeId, DirectedRoadEdge? Edge, bool IsVirtualExit, Guid? FinalEdgeId)>();
        var originSeedInfo = new Dictionary<Guid, SnapEntryCandidate>();

        foreach (var entry in originSnap.Candidates)
        {
            var entryCost = ComputeSubsegmentCost(graph, entry.EdgeId, entry.EntryDistanceMeters, request.OptimizationMode, constraints);
            if (!gScore.TryGetValue(entry.NodeId, out var existingG) || entryCost < existingG)
            {
                gScore[entry.NodeId] = entryCost;
                originSeedInfo[entry.NodeId] = entry;
                var h = ComputeHeuristic(graph.Nodes[entry.NodeId], goalLat, goalLon, request.OptimizationMode, maxSpeedMps);
                openSet.Enqueue(entry.NodeId, entryCost + h);
            }
        }

        if (bestDirectCost < double.PositiveInfinity)
        {
            gScore[virtualGoalId] = bestDirectCost;
            openSet.Enqueue(virtualGoalId, bestDirectCost);
        }

        var reachedGoal = false;

        while (openSet.TryDequeue(out var current, out _))
        {
            if (current == virtualGoalId)
            {
                reachedGoal = true;
                break;
            }

            if (!closedSet.Add(current))
                continue;

            var currentG = gScore[current];
            var currentNode = graph.Nodes[current];

            // Option 1: transition directly from current goal-adjacent node into virtual goal target
            if (goalExits.TryGetValue(current, out var exitCand))
            {
                var exitCost = ComputeSubsegmentCost(graph, exitCand.EdgeId, exitCand.EntryDistanceMeters, request.OptimizationMode, constraints);
                var tentativeGoalG = currentG + exitCost;
                if (!gScore.TryGetValue(virtualGoalId, out var existingGoalG) || tentativeGoalG < existingGoalG)
                {
                    gScore[virtualGoalId] = tentativeGoalG;
                    cameFrom[virtualGoalId] = (current, null, true, exitCand.EdgeId);
                    openSet.Enqueue(virtualGoalId, tentativeGoalG);
                }
            }

            // Option 2: explore directed outgoing edges
            if (!graph.Adjacency.TryGetValue(current, out var neighbors))
                continue;

            foreach (var dirEdge in neighbors)
            {
                if (closedSet.Contains(dirEdge.ToNodeId))
                    continue;

                if (!graph.Nodes.TryGetValue(dirEdge.ToNodeId, out var nextNode))
                    continue;

                if (!constraints.CanTraverse(dirEdge, currentNode, nextNode))
                    continue;

                var stepCost = ComputeEdgeTraversalCost(dirEdge, request.OptimizationMode, constraints);
                var tentativeG = currentG + stepCost;

                if (!gScore.TryGetValue(dirEdge.ToNodeId, out var prevNextG) || tentativeG < prevNextG)
                {
                    gScore[dirEdge.ToNodeId] = tentativeG;
                    cameFrom[dirEdge.ToNodeId] = (current, dirEdge, false, null);
                    var h = ComputeHeuristic(nextNode, goalLat, goalLon, request.OptimizationMode, maxSpeedMps);
                    openSet.Enqueue(dirEdge.ToNodeId, tentativeG + h);
                }
            }
        }

        if (!reachedGoal)
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                "No valid path connects origin and destination after enforcing one-way, closure, restricted zone, and MHE restrictions.",
                422));
        }

        // If direct same-edge route was strictly optimal and virtualGoal wasn't beaten via cameFrom
        if (directSameEdgeRoute is not null && !cameFrom.ContainsKey(virtualGoalId))
        {
            return Result.Success(directSameEdgeRoute);
        }

        if (!cameFrom.TryGetValue(virtualGoalId, out var goalLink))
        {
            return directSameEdgeRoute is not null
                ? Result.Success(directSameEdgeRoute)
                : Result.Failure<CalculatedRoute>(new DomainError("NO_VALID_ROUTE", "Failed to reconstruct path.", 422));
        }

        // Reconstruct node + edge sequence
        var nodesRev = new List<Guid>();
        var edgesRev = new List<DirectedRoadEdge>();
        var cursor = goalLink.PrevNodeId;
        nodesRev.Add(cursor);

        while (cameFrom.TryGetValue(cursor, out var step) && !step.IsVirtualExit && step.Edge is not null)
        {
            edgesRev.Add(step.Edge);
            cursor = step.PrevNodeId;
            nodesRev.Add(cursor);
        }

        nodesRev.Reverse();
        edgesRev.Reverse();

        var startSeed = originSeedInfo[nodesRev[0]];
        var nodeIds = new List<Guid>(nodesRev);
        var edgeIds = new List<Guid>();
        var polyline = new List<double[]>();
        double totalDist = 0;
        double totalDuration = 0;

        // If origin snapped mid-edge, include origin snapped point and partial entry edge distance/duration
        if (startSeed.EdgeId.HasValue && startSeed.EntryDistanceMeters > 0.01)
        {
            edgeIds.Add(startSeed.EdgeId.Value);
            AddSubsegmentMetrics(graph, startSeed.EdgeId.Value, startSeed.EntryDistanceMeters, constraints, ref totalDist, ref totalDuration);
            AddCoordIfDistinct(polyline, originSnap.ProjectedLatitude, originSnap.ProjectedLongitude);
        }

        foreach (var nodeId in nodeIds)
        {
            var n = graph.Nodes[nodeId];
            AddCoordIfDistinct(polyline, n.Latitude, n.Longitude);
        }

        foreach (var e in edgesRev)
        {
            edgeIds.Add(e.EdgeId);
            totalDist += e.DistanceMeters;
            totalDuration += e.DistanceMeters / Math.Min(e.SpeedLimitMps, constraints.MheDefaultSpeedMps);
        }

        // If goal snapped mid-edge, include trailing sub-segment distance/duration and projected destination
        if (goalLink.FinalEdgeId.HasValue)
        {
            var exitInfo = goalExits[goalLink.PrevNodeId];
            if (exitInfo.EntryDistanceMeters > 0.01)
            {
                if (edgeIds.Count == 0 || edgeIds[^1] != goalLink.FinalEdgeId.Value)
                {
                    edgeIds.Add(goalLink.FinalEdgeId.Value);
                }
                AddSubsegmentMetrics(graph, goalLink.FinalEdgeId.Value, exitInfo.EntryDistanceMeters, constraints, ref totalDist, ref totalDuration);
                AddCoordIfDistinct(polyline, goalSnap.ProjectedLatitude, goalSnap.ProjectedLongitude);
            }
        }

        if (directSameEdgeRoute is not null)
        {
            var directBetter = request.OptimizationMode == RouteOptimizationMode.FastestTime
                ? directSameEdgeRoute.EstimatedDurationSeconds <= totalDuration
                : directSameEdgeRoute.TotalDistanceMeters <= totalDist;
            if (directBetter)
                return Result.Success(directSameEdgeRoute);
        }

        return Result.Success(new CalculatedRoute(
            legType,
            nodeIds,
            edgeIds,
            polyline,
            Math.Round(totalDist, 2),
            Math.Round(totalDuration, 1),
            nodeIds[0],
            nodeIds[^1],
            algId,
            "VALID",
            utcNow));
    }

    private static CalculatedRoute? TryBuildSameEdgeRoute(
        RoadGraph graph,
        RouteRequest request,
        RouteLegType legType,
        MheRoutingConstraints constraints,
        RoadSnapResult originSnap,
        RoadSnapResult goalSnap,
        string algorithmId,
        DateTimeOffset utcNow,
        ref double bestDirectCost)
    {
        if (!originSnap.MatchedEdgeId.HasValue
            || !goalSnap.MatchedEdgeId.HasValue
            || originSnap.MatchedEdgeId.Value != goalSnap.MatchedEdgeId.Value)
        {
            return null;
        }

        var edge = graph.Edges.FirstOrDefault(e => e.Id == originSnap.MatchedEdgeId.Value);
        if (edge is null) return null;

        var origCand = originSnap.Candidates.FirstOrDefault(c => c.EdgeId == edge.Id);
        var goalCand = goalSnap.Candidates.FirstOrDefault(c => c.EdgeId == edge.Id);
        if (origCand is null || goalCand is null) return null;

        var tOrigin = origCand.ProjectedFractionT;
        var tGoal = goalCand.ProjectedFractionT;

        if (edge.IsOneWay && tGoal < tOrigin - 1e-6)
            return null;

        var fracDelta = Math.Abs(tGoal - tOrigin);
        var dist = Math.Round(edge.DistanceMeters * fracDelta, 2);
        var effSpeed = Math.Min(edge.SpeedLimitMps, constraints.MheDefaultSpeedMps);
        var dur = Math.Round(dist / effSpeed, 1);

        bestDirectCost = request.OptimizationMode == RouteOptimizationMode.FastestTime ? dur : dist;

        var isForward = tGoal >= tOrigin;
        var startNodeId = isForward ? edge.StartNodeId : edge.EndNodeId;
        var endNodeId = isForward ? edge.EndNodeId : edge.StartNodeId;

        var polyline = new List<double[]>();
        AddCoordIfDistinct(polyline, originSnap.ProjectedLatitude, originSnap.ProjectedLongitude);
        AddCoordIfDistinct(polyline, goalSnap.ProjectedLatitude, goalSnap.ProjectedLongitude);

        return new CalculatedRoute(
            legType,
            [startNodeId, endNodeId],
            [edge.Id],
            polyline,
            dist,
            dur,
            startNodeId,
            endNodeId,
            algorithmId,
            "VALID",
            utcNow);
    }

    private static double ComputeHeuristic(
        RoadNodeModel node,
        double goalLat,
        double goalLon,
        RouteOptimizationMode mode,
        double maxSpeedMps)
    {
        var distMeters = GeoMath.HaversineMeters(node.Latitude, node.Longitude, goalLat, goalLon);
        return mode == RouteOptimizationMode.FastestTime
            ? distMeters / Math.Max(0.5, maxSpeedMps)
            : distMeters;
    }

    private static double ComputeEdgeTraversalCost(
        DirectedRoadEdge edge,
        RouteOptimizationMode mode,
        MheRoutingConstraints constraints)
    {
        if (mode == RouteOptimizationMode.FastestTime)
        {
            var effSpeed = Math.Min(edge.SpeedLimitMps, constraints.MheDefaultSpeedMps);
            return edge.DistanceMeters / Math.Max(0.2, effSpeed);
        }

        return edge.DistanceMeters;
    }

    private static double ComputeSubsegmentCost(
        RoadGraph graph,
        Guid? edgeId,
        double distMeters,
        RouteOptimizationMode mode,
        MheRoutingConstraints constraints)
    {
        if (mode != RouteOptimizationMode.FastestTime || !edgeId.HasValue)
            return distMeters;

        var edge = graph.Edges.FirstOrDefault(e => e.Id == edgeId.Value);
        var edgeSpeed = edge?.SpeedLimitMps ?? constraints.MheDefaultSpeedMps;
        return distMeters / Math.Max(0.2, Math.Min(edgeSpeed, constraints.MheDefaultSpeedMps));
    }

    private static void AddSubsegmentMetrics(
        RoadGraph graph,
        Guid edgeId,
        double distMeters,
        MheRoutingConstraints constraints,
        ref double totalDist,
        ref double totalDuration)
    {
        var edge = graph.Edges.FirstOrDefault(e => e.Id == edgeId);
        var effSpeed = Math.Min(edge?.SpeedLimitMps ?? constraints.MheDefaultSpeedMps, constraints.MheDefaultSpeedMps);
        totalDist += distMeters;
        totalDuration += distMeters / Math.Max(0.2, effSpeed);
    }

    private static void AddCoordIfDistinct(List<double[]> coords, double lat, double lon)
    {
        if (coords.Count > 0)
        {
            var last = coords[^1];
            if (Math.Abs(last[0] - lat) < 1e-7 && Math.Abs(last[1] - lon) < 1e-7)
                return;
        }
        coords.Add([lat, lon]);
    }
}
