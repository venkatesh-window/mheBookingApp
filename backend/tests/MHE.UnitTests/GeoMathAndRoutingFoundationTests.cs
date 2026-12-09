using MHE.Application.Common;
using MHE.Application.Modules.Routing;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.UnitTests;

public sealed class GeoMathAndRoutingFoundationTests
{
    [Fact]
    public void HaversineMeters_KnownDistance_MatchesWithinTolerance()
    {
        // ~111.19 meters per 0.001 degree latitude
        var d = GeoMath.HaversineMeters(0.0, 0.0, 0.001, 0.0);
        Assert.InRange(d, 110.5, 111.5);
    }

    [Fact]
    public void IsValidCoordinate_OutOfBounds_ReturnsFalse()
    {
        Assert.False(GeoMath.IsValidCoordinate(91.0, 0.0));
        Assert.False(GeoMath.IsValidCoordinate(0.0, -181.0));
        Assert.False(GeoMath.IsValidCoordinate(double.NaN, 10.0));
        Assert.True(GeoMath.IsValidCoordinate(40.693, -89.589));
    }

    [Fact]
    public async Task RoutingFoundationService_MissingRoadNetwork_ReturnsNoValidRoute()
    {
        var emptyGraph = new RoadGraph(
            Guid.NewGuid(),
            new Dictionary<Guid, RoadNodeModel>(),
            Array.Empty<RoadEdgeModel>());

        var repo = new StubRoadGraphRepository(emptyGraph);
        var svc = new RoutingFoundationService(repo);

        var res = await svc.CalculateRouteAsync(
            new RouteRequest(emptyGraph.FactoryId, 0.0, 0.0, 0.002, 0.002, "FORKLIFT"),
            RouteLegType.LegToPickup);

        Assert.True(res.IsFailure);
        Assert.Equal("NO_VALID_ROUTE", res.Error.Code);
    }

    private sealed class StubRoadGraphRepository : IFactoryRoadGraphRepository
    {
        private readonly RoadGraph _graph;
        public StubRoadGraphRepository(RoadGraph graph) => _graph = graph;
        public Task<RoadGraph> GetFactoryGraphAsync(Guid factoryId, CancellationToken ct = default) => Task.FromResult(_graph);
        public Task<FactoryRoadEdge?> GetEdgeByIdAsync(Guid factoryId, Guid edgeId, CancellationToken ct = default) => Task.FromResult<FactoryRoadEdge?>(null);
        public Task<bool> UpdateEdgeStatusAsync(Guid factoryId, Guid edgeId, RoadStatus status, CancellationToken ct = default) => Task.FromResult(false);
        public void InvalidateCache(Guid factoryId) { }
    }
}
