using MHE.Domain.Common;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.UnitTests;

public sealed class AStarRoutingEngineTests
{
    private readonly AStarRoutingEngine _engine = new();
    private readonly RoadNetworkSnapper _snapper = new();
    private readonly DateTimeOffset _now = new(2026, 12, 8, 10, 0, 0, TimeSpan.Zero);

    private static RoadNodeModel Node(Guid factoryId, string code, double lat, double lon, bool restricted = false, bool active = true) =>
        new(Guid.NewGuid(), factoryId, code, code, RoadNodeType.Intersection, lat, lon, restricted, active);

    private static RoadEdgeModel Edge(
        Guid factoryId,
        RoadNodeModel from,
        RoadNodeModel to,
        string code,
        double? distanceMeters = null,
        bool isOneWay = false,
        RoadStatus status = RoadStatus.Open,
        bool restricted = false,
        string[]? allowedMhe = null,
        double? maxWeightKg = null,
        double? maxHeightMeters = null,
        double? maxWidthMeters = null,
        double speedLimitMps = 4.0,
        RoadType roadType = RoadType.MainAisle) =>
        new(
            Guid.NewGuid(),
            factoryId,
            from.Id,
            to.Id,
            code,
            distanceMeters ?? Math.Round(GeoMath.HaversineMeters(from.Latitude, from.Longitude, to.Latitude, to.Longitude), 2),
            roadType,
            isOneWay,
            status,
            restricted,
            allowedMhe ?? Array.Empty<string>(),
            maxWeightKg,
            maxHeightMeters,
            maxWidthMeters,
            speedLimitMps);

    [Fact]
    public void SimpleConnectedGraph_FindsExactPath()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var n3 = Node(fid, "N3", 20.0020, 70.0000);
        var e1 = Edge(fid, n1, n2, "E1");
        var e2 = Edge(fid, n2, n3, "E2");

        var graph = RoadGraphBuilder.Build(fid, [n1, n2, n3], [e1, e2]);
        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, n1.Latitude, n1.Longitude, n3.Latitude, n3.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsSuccess);
        Assert.Equal([n1.Id, n2.Id, n3.Id], res.Value.NodeIds);
        Assert.Equal([e1.Id, e2.Id], res.Value.EdgeIds);
        Assert.Equal("ASTAR_HAVERSINE_V1", res.Value.AlgorithmIdentifier);
        Assert.Equal("VALID", res.Value.RouteStatus);
    }

    [Fact]
    public void MultiplePaths_SelectsShortestPathOverLongerDetour()
    {
        var fid = Guid.NewGuid();
        var a = Node(fid, "A", 20.0000, 70.0000);
        var bShort = Node(fid, "B_SHORT", 20.0010, 70.0000);
        var bLong = Node(fid, "B_LONG", 20.0010, 70.0025);
        var c = Node(fid, "C", 20.0020, 70.0000);

        var eAbShort = Edge(fid, a, bShort, "E_AB_S");
        var eBcShort = Edge(fid, bShort, c, "E_BC_S");
        var eAbLong = Edge(fid, a, bLong, "E_AB_L");
        var eBcLong = Edge(fid, bLong, c, "E_BC_L");

        var graph = RoadGraphBuilder.Build(fid, [a, bShort, bLong, c], [eAbLong, eBcLong, eAbShort, eBcShort]);
        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, a.Latitude, a.Longitude, c.Latitude, c.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsSuccess);
        Assert.Equal([a.Id, bShort.Id, c.Id], res.Value.NodeIds);
        Assert.Equal([eAbShort.Id, eBcShort.Id], res.Value.EdgeIds);
    }

    [Fact]
    public void FastestTimeMode_PrefersHigherSpeedCorridorOverSlowAisle()
    {
        var fid = Guid.NewGuid();
        var a = Node(fid, "A", 20.0000, 70.0000);
        var bSlow = Node(fid, "B_SLOW", 20.0010, 70.0000);
        var bFast = Node(fid, "B_FAST", 20.0010, 70.0008);
        var c = Node(fid, "C", 20.0020, 70.0000);

        // Slightly shorter distance (~222m) at 1.0 m/s (~222s)
        var eSlow1 = Edge(fid, a, bSlow, "SLOW1", speedLimitMps: 1.0);
        var eSlow2 = Edge(fid, bSlow, c, "SLOW2", speedLimitMps: 1.0);
        // Slightly wider path (~278m) at 5.0 m/s with 5 m/s MHE (~56s)
        var eFast1 = Edge(fid, a, bFast, "FAST1", speedLimitMps: 5.0);
        var eFast2 = Edge(fid, bFast, c, "FAST2", speedLimitMps: 5.0);

        var graph = RoadGraphBuilder.Build(fid, [a, bSlow, bFast, c], [eSlow1, eSlow2, eFast1, eFast2]);
        var res = _engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, a.Latitude, a.Longitude, c.Latitude, c.Longitude, "FL_3T", OptimizationMode: RouteOptimizationMode.FastestTime, MheDefaultSpeedMps: 5.0),
            RouteLegType.LegToDestination,
            _now);

        Assert.True(res.IsSuccess);
        Assert.Equal([a.Id, bFast.Id, c.Id], res.Value.NodeIds);
        Assert.Equal("ASTAR_TRAVEL_TIME_V1", res.Value.AlgorithmIdentifier);
    }

    [Fact]
    public void DisconnectedGraph_ReturnsNoValidRoute()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0005, 70.0000);
        var n3 = Node(fid, "N3", 20.0015, 70.0000);
        var n4 = Node(fid, "N4", 20.0020, 70.0000);

        var graph = RoadGraphBuilder.Build(fid, [n1, n2, n3, n4], [Edge(fid, n1, n2, "E1"), Edge(fid, n3, n4, "E2")]);
        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, n1.Latitude, n1.Longitude, n4.Latitude, n4.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", res.Error.Code);
    }

    [Fact]
    public void OneWayRoad_PreventsReverseTraversal_ReroutesOrFails()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var nDetour = Node(fid, "ND", 20.0005, 70.0010);

        // Direct link is one-way N1 -> N2 only; return requires loop N2 -> NDetour -> N1
        var eDirect = Edge(fid, n1, n2, "DIRECT_ONEWAY", isOneWay: true);
        var eBack1 = Edge(fid, n2, nDetour, "BACK1", isOneWay: true);
        var eBack2 = Edge(fid, nDetour, n1, "BACK2", isOneWay: true);

        var graph = RoadGraphBuilder.Build(fid, [n1, n2, nDetour], [eDirect, eBack1, eBack2]);

        var resRev = _engine.FindShortestRoute(graph, new RouteRequest(fid, n2.Latitude, n2.Longitude, n1.Latitude, n1.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);
        Assert.True(resRev.IsSuccess);
        Assert.Equal([n2.Id, nDetour.Id, n1.Id], resRev.Value.NodeIds);

        // If loop edges absent, reverse direction fails cleanly with NO_VALID_ROUTE
        var oneEdgeOnly = RoadGraphBuilder.Build(fid, [n1, n2], [eDirect]);
        var resFail = _engine.FindShortestRoute(oneEdgeOnly, new RouteRequest(fid, n2.Latitude, n2.Longitude, n1.Latitude, n1.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);
        Assert.True(resFail.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", resFail.Error.Code);
    }

    [Fact]
    public void ClosedRoad_IsExcluded_UsesOpenAlternate()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var nMidClosed = Node(fid, "MC", 20.0010, 70.0000);
        var nMidOpen = Node(fid, "MO", 20.0010, 70.0012);
        var n4 = Node(fid, "N4", 20.0020, 70.0000);

        var eClosed = Edge(fid, n1, nMidClosed, "E_CLOSED", status: RoadStatus.Closed);
        var eAfterClosed = Edge(fid, nMidClosed, n4, "E_AC");
        var eOpen1 = Edge(fid, n1, nMidOpen, "E_OPEN1");
        var eOpen2 = Edge(fid, nMidOpen, n4, "E_OPEN2");

        var graph = RoadGraphBuilder.Build(fid, [n1, nMidClosed, nMidOpen, n4], [eClosed, eAfterClosed, eOpen1, eOpen2]);
        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, n1.Latitude, n1.Longitude, n4.Latitude, n4.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsSuccess);
        Assert.Equal([n1.Id, nMidOpen.Id, n4.Id], res.Value.NodeIds);
        Assert.DoesNotContain(eClosed.Id, res.Value.EdgeIds);
    }

    [Fact]
    public void RestrictedZone_NodeOrEdge_IsNeverTraversed()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var nRestNode = Node(fid, "N_REST", 20.0010, 70.0000, restricted: true);
        var n2 = Node(fid, "N2", 20.0020, 70.0000);

        var eThroughNode = Edge(fid, n1, nRestNode, "E_RN1");
        var eOutNode = Edge(fid, nRestNode, n2, "E_RN2");
        var eRestEdge = Edge(fid, n1, n2, "E_RE", restricted: true);

        var graph = RoadGraphBuilder.Build(fid, [n1, nRestNode, n2], [eThroughNode, eOutNode, eRestEdge]);
        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, n1.Latitude, n1.Longitude, n2.Latitude, n2.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", res.Error.Code);
    }

    [Fact]
    public void MheClearanceAndTypeRestrictions_AreStrictlyEnforced()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var nLowBridge = Node(fid, "N_LOW", 20.0010, 70.0000);
        var nHeavyOk = Node(fid, "N_WIDE", 20.0010, 70.0015);
        var n2 = Node(fid, "N2", 20.0020, 70.0000);

        // Narrow/low doorway: only allowed for PALLET_JACK, max weight 1500kg, max height 2.1m, max width 1.2m
        var eLow1 = Edge(fid, n1, nLowBridge, "LOW1", allowedMhe: ["PALLET_JACK"], maxWeightKg: 1500, maxHeightMeters: 2.1, maxWidthMeters: 1.2);
        var eLow2 = Edge(fid, nLowBridge, n2, "LOW2");
        // Main heavy aisle: open to all up to 10000kg
        var eHeavy1 = Edge(fid, n1, nHeavyOk, "HVY1", maxWeightKg: 10000, maxHeightMeters: 5.0, maxWidthMeters: 4.0);
        var eHeavy2 = Edge(fid, nHeavyOk, n2, "HVY2");

        var graph = RoadGraphBuilder.Build(fid, [n1, nLowBridge, nHeavyOk, n2], [eLow1, eLow2, eHeavy1, eHeavy2]);

        // Heavy tall 3T forklift detours cleanly to heavy aisle
        var resForklift = _engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, n1.Latitude, n1.Longitude, n2.Latitude, n2.Longitude, "FL_3T", AssetWeightKg: 4200, AssetHeightMeters: 2.8, AssetWidthMeters: 1.5),
            RouteLegType.LegToDestination,
            _now);
        Assert.True(resForklift.IsSuccess);
        Assert.Equal([n1.Id, nHeavyOk.Id, n2.Id], resForklift.Value.NodeIds);

        // Compact light pallet jack takes short corridor
        var resPallet = _engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, n1.Latitude, n1.Longitude, n2.Latitude, n2.Longitude, "PALLET_JACK", AssetWeightKg: 800, AssetHeightMeters: 1.4, AssetWidthMeters: 0.9),
            RouteLegType.LegToDestination,
            _now);
        Assert.True(resPallet.IsSuccess);
        Assert.Equal([n1.Id, nLowBridge.Id, n2.Id], resPallet.Value.NodeIds);
    }

    [Fact]
    public void InvalidNodeOrOffNetworkCoordinates_ReturnsNoValidRoute()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var graph = RoadGraphBuilder.Build(fid, [n1, n2], [Edge(fid, n1, n2, "E1")]);

        var resBadNode = _engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, n1.Latitude, n1.Longitude, n2.Latitude, n2.Longitude, "FL_3T", ExplicitStartNodeId: Guid.NewGuid()),
            RouteLegType.LegToPickup,
            _now);
        Assert.True(resBadNode.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", resBadNode.Error.Code);

        // Coordinate 5km away outside max snap radius
        var resFar = _engine.FindShortestRoute(
            graph,
            new RouteRequest(fid, 20.0500, 70.0000, n2.Latitude, n2.Longitude, "FL_3T"),
            RouteLegType.LegToPickup,
            _now);
        Assert.True(resFar.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", resFar.Error.Code);
    }

    [Fact]
    public void CrossFactoryGraphIsolation_ExcludesForeignNodesAndEdges()
    {
        var factoryA = Guid.NewGuid();
        var factoryB = Guid.NewGuid();

        var a1 = Node(factoryA, "A1", 20.0000, 70.0000);
        var bMid = Node(factoryB, "B_FOREIGN", 20.0010, 70.0000);
        var a2 = Node(factoryA, "A2", 20.0020, 70.0000);

        // Foreign node & bridging edge illegally passed into factoryA build
        var graph = RoadGraphBuilder.Build(
            factoryA,
            [a1, bMid, a2],
            [Edge(factoryA, a1, bMid, "BAD1"), Edge(factoryB, bMid, a2, "BAD2")]);

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Empty(graph.Edges);

        var res = _engine.FindShortestRoute(graph, new RouteRequest(factoryA, a1.Latitude, a1.Longitude, a2.Latitude, a2.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);
        Assert.True(res.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", res.Error.Code);
    }

    [Fact]
    public void StartAndDestinationAtSameNode_ReturnsZeroDistanceRoute()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var graph = RoadGraphBuilder.Build(fid, [n1, n2], [Edge(fid, n1, n2, "E1")]);

        var res = _engine.FindShortestRoute(graph, new RouteRequest(fid, n1.Latitude, n1.Longitude, n1.Latitude, n1.Longitude, "FL_3T"), RouteLegType.LegToPickup, _now);

        Assert.True(res.IsSuccess);
        Assert.Equal([n1.Id], res.Value.NodeIds);
        Assert.Empty(res.Value.EdgeIds);
        Assert.Equal(0.0, res.Value.TotalDistanceMeters);
        Assert.Equal(0.0, res.Value.EstimatedDurationSeconds);
    }

    [Fact]
    public void MissingRoadNetworkDataset_ReturnsNoValidRoute()
    {
        var fid = Guid.NewGuid();
        var empty = RoadGraphBuilder.Build(fid, Array.Empty<RoadNodeModel>(), Array.Empty<RoadEdgeModel>());

        var res = _engine.FindShortestRoute(empty, new RouteRequest(fid, 20.0, 70.0, 20.001, 70.001, "FL_3T"), RouteLegType.LegToPickup, _now);
        Assert.True(res.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", res.Error.Code);
    }

    [Fact]
    public void GraphBuilder_DeduplicatesDuplicateEdges_AndIgnoresInvalidOrSelfLoops()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var badCoord = Node(fid, "BAD", 95.0, 70.0);

        var eGoodFast = Edge(fid, n1, n2, "E1", distanceMeters: 110.0);
        var eDupLonger = Edge(fid, n1, n2, "E1_DUP", distanceMeters: 150.0);
        var eSelfLoop = new RoadEdgeModel(Guid.NewGuid(), fid, n1.Id, n1.Id, "SELF", 10, RoadType.MainAisle, false, RoadStatus.Open, false, [], null, null, null, 3.0);
        var eMissingNode = new RoadEdgeModel(Guid.NewGuid(), fid, n1.Id, badCoord.Id, "MISS", 50, RoadType.MainAisle, false, RoadStatus.Open, false, [], null, null, null, 3.0);

        var graph = RoadGraphBuilder.Build(fid, [n1, n2, badCoord], [eDupLonger, eGoodFast, eSelfLoop, eMissingNode]);

        Assert.Equal(2, graph.Stats.ActiveNodeCount);
        Assert.Equal(1, graph.Stats.ValidUniqueEdgeCount);
        Assert.Equal(1, graph.Stats.DuplicateEdgeCount);
        Assert.Equal(2, graph.Stats.IgnoredOrInvalidEdgeCount);
        Assert.Equal(110.0, graph.Edges.Single().DistanceMeters);
    }

    [Fact]
    public void RoadSnapper_AvoidsRestrictedEdge_AndAppliesContinuityHysteresis()
    {
        var fid = Guid.NewGuid();
        var n1 = Node(fid, "N1", 20.0000, 70.0000);
        var n2 = Node(fid, "N2", 20.0010, 70.0000);
        var n3 = Node(fid, "N3", 20.0000, 70.00012); // ~12m east parallel aisle
        var n4 = Node(fid, "N4", 20.0010, 70.00012);

        var eRestrictedCloser = Edge(fid, n1, n2, "E_REST", restricted: true);
        var eOpenParallel = Edge(fid, n3, n4, "E_OPEN");
        var graph = RoadGraphBuilder.Build(fid, [n1, n2, n3, n4], [eRestrictedCloser, eOpenParallel]);

        // GPS point right on restricted edge snaps instead to nearest OPEN edge E_OPEN!
        var snap = _snapper.SnapToNetwork(graph, 20.0005, 70.0000, new MheRoutingConstraints("FL_3T"));
        Assert.True(snap.Succeeded);
        Assert.Equal(eOpenParallel.Id, snap.MatchedEdgeId);

        // Two open parallel aisles 10m apart: preferred previous edge retains lock on jitter
        var eOpen1 = Edge(fid, n1, n2, "E_LEFT", restricted: false);
        var bothOpenGraph = RoadGraphBuilder.Build(fid, [n1, n2, n3, n4], [eOpen1, eOpenParallel]);
        var snapMid = _snapper.SnapToNetwork(
            bothOpenGraph,
            20.0005,
            70.00007, // slightly closer to E_OPEN (7m east vs 5m west? Wait: 0.00007 is ~7.3m east of E_LEFT and ~5.2m west of E_OPEN)
            new MheRoutingConstraints("FL_3T"),
            new SnapOptions(PreferredEdgeId: eOpen1.Id));
        Assert.True(snapMid.Succeeded);
        Assert.Equal(eOpen1.Id, snapMid.MatchedEdgeId);
    }
}
