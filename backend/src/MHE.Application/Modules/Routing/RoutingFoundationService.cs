using MHE.Application.Common;
using MHE.Domain.Common;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.Application.Modules.Routing;

/// <summary>
/// Phase 5 A* routing service delegating to the domain IAStarRoutingEngine
/// against factory-isolated road graphs. Always returns NO_VALID_ROUTE cleanly when
/// the road network is absent, disconnected, or blocked by MHE/road restrictions.
/// </summary>
public sealed class RoutingFoundationService : IRoutingService
{
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly IAStarRoutingEngine _engine;
    private readonly IClock _clock;

    public RoutingFoundationService(IFactoryRoadGraphRepository roadGraphRepo)
        : this(roadGraphRepo, new AStarRoutingEngine(), new UtcFallbackClock())
    {
    }

    public RoutingFoundationService(
        IFactoryRoadGraphRepository roadGraphRepo,
        IAStarRoutingEngine engine,
        IClock clock)
    {
        _roadGraphRepo = roadGraphRepo;
        _engine = engine;
        _clock = clock;
    }

    public async Task<Result<CalculatedRoute>> CalculateRouteAsync(
        RouteRequest request,
        RouteLegType legType,
        CancellationToken ct = default)
    {
        var graph = await _roadGraphRepo.GetFactoryGraphAsync(request.FactoryId, ct);
        if (!graph.HasNavigableNetwork)
        {
            return Result.Failure<CalculatedRoute>(new DomainError(
                "NO_VALID_ROUTE",
                "Factory road network dataset has not been imported yet. Cannot compute factory route.",
                422));
        }

        return _engine.FindShortestRoute(graph, request, legType, _clock.UtcNow);
    }

    private sealed class UtcFallbackClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }
}
