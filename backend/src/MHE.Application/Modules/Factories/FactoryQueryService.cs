using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Routing;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Factories;

public interface IFactoryRepository
{
    Task<Factory?> GetFactoryWithConfigAsync(Guid factoryId, CancellationToken ct = default);
    Task<Factory?> GetFactoryByCodeAsync(string code, CancellationToken ct = default);
    Task<IReadOnlyList<FactoryLocation>> GetLocationsAsync(
        Guid factoryId,
        string? search,
        BookingLocationRole? role,
        CancellationToken ct = default);
    Task<FactoryLocation?> GetLocationByIdAsync(Guid factoryId, Guid locationId, CancellationToken ct = default);
    Task UpdateDispatchConfigAsync(FactoryDispatchConfig config, CancellationToken ct = default);
}

public interface IProvisioningRepository
{
    Task<ProvisionedContext?> GetActiveContextByTokenHashAsync(string tokenHash, CancellationToken ct = default);
    Task<ProvisionedContext?> GetContextByIdAsync(Guid id, CancellationToken ct = default);
    Task AddContextAsync(ProvisionedContext context, CancellationToken ct = default);
    Task RevokeContextAsync(Guid factoryId, Guid provisionedContextId, CancellationToken ct = default);
}

public sealed class FactoryQueryService
{
    private readonly IFactoryRepository _factories;
    private readonly IFactoryRoadGraphRepository _roadGraph;
    private readonly ICurrentFactoryContext _context;

    public FactoryQueryService(
        IFactoryRepository factories,
        IFactoryRoadGraphRepository roadGraph,
        ICurrentFactoryContext context)
    {
        _factories = factories;
        _roadGraph = roadGraph;
        _context = context;
    }

    public async Task<FactoryContextDto> GetAuthorizedFactoryContextAsync(CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var factory = await _factories.GetFactoryWithConfigAsync(_context.FactoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory does not exist or is inactive.", 404);

        var cfg = factory.DispatchConfig ?? new FactoryDispatchConfig { FactoryId = factory.Id };

        return new FactoryContextDto(
            factory.Id,
            factory.Code,
            factory.Name,
            factory.Timezone,
            factory.CenterLatitude,
            factory.CenterLongitude,
            factory.GeofenceRadiusMeters,
            factory.GeofencePolygonGeoJson,
            _context.ContextType!.Value,
            _context.DriverId,
            _context.DeviceOrStationCode,
            new FactoryDispatchConfigDto(
                cfg.InitialRadiusMeters,
                cfg.RadiusIncrementMeters,
                cfg.ExpansionIntervalSeconds,
                cfg.MaxRadiusMeters,
                cfg.ScheduledReleaseLeadMinutes,
                cfg.ScheduledBookingGraceMinutes,
                cfg.OtpTtlSeconds,
                cfg.OtpMaxAttempts,
                cfg.DelayThresholdSeconds,
                cfg.RouteDeviationThresholdMeters,
                cfg.RouteDeviationConsecutivePoints,
                cfg.StaleLocationThresholdSeconds,
                cfg.DriverHeartbeatTtlSeconds,
                cfg.ReNotifyAfterRejection,
                cfg.RequireEmployeeDeliveryConfirmation,
                cfg.OtpResendCooldownSeconds,
                cfg.OtpLockoutSeconds,
                cfg.PickupGeofenceRadiusMeters,
                cfg.DeliveryGeofenceRadiusMeters,
                cfg.ArrivalMaxGpsAccuracyMeters,
                cfg.ArrivalMaxGpsAgeSeconds));
    }

    public async Task<IReadOnlyList<FactoryLocationDto>> GetLocationsAsync(
        string? search,
        string? role,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        BookingLocationRole? parsedRole = null;
        if (!string.IsNullOrWhiteSpace(role))
        {
            if (!Enum.TryParse<BookingLocationRole>(role, ignoreCase: true, out var r))
                throw new AppDomainException("INVALID_LOCATION_ROLE", $"Invalid location role '{role}'.", 400);
            parsedRole = r;
        }

        var items = await _factories.GetLocationsAsync(_context.FactoryId, search, parsedRole, ct);
        return items
            .Select(x => new FactoryLocationDto(
                x.Id,
                x.Code,
                x.Name,
                x.LocationType.ToSnakeUpper(),
                x.ZoneName,
                x.Latitude,
                x.Longitude,
                x.LocalX,
                x.LocalY,
                x.IsPickupAllowed,
                x.IsDropAllowed))
            .ToList();
    }

    public async Task<IReadOnlyList<FactoryRoadSegmentDto>> GetRoadsAsync(CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var graph = await _roadGraph.GetFactoryGraphAsync(_context.FactoryId, ct);
        return graph.Edges
            .Where(e => e.RoadStatus == RoadStatus.Open
                && !e.IsRestrictedZone
                && (e.RoadType == RoadType.MainAisle || e.RoadType == RoadType.CrossAisle)
                && graph.Nodes.ContainsKey(e.StartNodeId)
                && graph.Nodes.ContainsKey(e.EndNodeId))
            .OrderBy(e => e.EdgeCode, StringComparer.OrdinalIgnoreCase)
            .Select(e =>
            {
                var start = graph.Nodes[e.StartNodeId];
                var end = graph.Nodes[e.EndNodeId];
                return new FactoryRoadSegmentDto(
                    e.Id,
                    e.EdgeCode,
                    e.RoadType.ToSnakeUpper(),
                    start.Latitude,
                    start.Longitude,
                    end.Latitude,
                    end.Longitude);
            })
            .ToList();
    }
}
