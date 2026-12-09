using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using Factory = MHE.Domain.Entities.Factory;

namespace MHE.Application.Modules.Validation;

public sealed record FactoryValidationSnapshot(
    Factory Factory,
    FactoryDispatchConfig? DispatchConfig,
    IReadOnlyList<FactoryLocation> Locations,
    IReadOnlyList<FactoryRoadNode> RoadNodes,
    IReadOnlyList<FactoryRoadEdge> RoadEdges,
    IReadOnlyList<MheType> MheTypes,
    IReadOnlyList<MheAsset> MheAssets,
    IReadOnlyList<DriverFactoryAssignment> DriverAssignments,
    IReadOnlyList<DriverQualification> DriverQualifications,
    IReadOnlyList<DriverAvailability> DriverAvailabilities);

public interface IFactoryValidationRepository
{
    Task<FactoryValidationSnapshot?> GetFactorySnapshotAsync(Guid factoryId, CancellationToken ct = default);
}

public sealed class FactoryDatasetValidationService
{
    private const double OffNetworkThresholdMeters = 75.0;

    private readonly IFactoryValidationRepository _repo;
    private readonly AdminAccessGuard _guard;
    private readonly IClock _clock;

    public FactoryDatasetValidationService(
        IFactoryValidationRepository repo,
        AdminAccessGuard guard,
        IClock clock)
    {
        _repo = repo;
        _guard = guard;
        _clock = clock;
    }

    public async Task<FactoryDatasetValidationReportDto> ValidateFactoryDatasetAsync(Guid? requestedFactoryId, CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "VALIDATE_FACTORY_DATASET",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        var snap = await _repo.GetFactorySnapshotAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Authorized factory was not found.", 404);

        return EvaluateSnapshot(snap, _clock.UtcNow);
    }

    public static FactoryDatasetValidationReportDto EvaluateSnapshot(FactoryValidationSnapshot snap, DateTimeOffset utcNow)
    {
        var f = snap.Factory;
        var findings = new List<DatasetValidationFindingDto>();

        void AddError(string cat, string code, string entityType, string entityCode, string msg) =>
            findings.Add(new("ERROR", cat, code, entityType, entityCode, msg));

        void AddWarning(string cat, string code, string entityType, string entityCode, string msg) =>
            findings.Add(new("WARNING", cat, code, entityType, entityCode, msg));

        // 1. Factory boundaries & dispatch configuration
        if (!GeoMath.IsValidCoordinate(f.CenterLatitude, f.CenterLongitude) || f.GeofenceRadiusMeters <= 0)
            AddError("FACTORY", "INVALID_FACTORY_GEOMETRY", "Factory", f.Code, "Factory center coordinates or geofence radius are invalid.");

        var cfg = snap.DispatchConfig;
        if (cfg is null)
        {
            AddError("CONFIG", "MISSING_DISPATCH_CONFIG", "FactoryDispatchConfig", f.Code, "Factory dispatch configuration row is missing.");
        }
        else if (cfg.MaxRadiusMeters < cfg.InitialRadiusMeters || cfg.ExpansionIntervalSeconds <= 0)
        {
            AddError("CONFIG", "INVALID_DISPATCH_CONFIG", "FactoryDispatchConfig", f.Code, "Dispatch config radius bounds or interval are invalid.");
        }

        // 2. Locations
        var activeLocations = snap.Locations.Where(l => l.IsActive).ToList();
        var pickupCount = activeLocations.Count(l => l.IsPickupAllowed);
        var dropCount = activeLocations.Count(l => l.IsDropAllowed);

        if (pickupCount == 0)
            AddError("LOCATIONS", "NO_ACTIVE_PICKUP_LOCATIONS", "FactoryLocation", f.Code, "At least one active pickup location is required.");
        if (dropCount == 0)
            AddError("LOCATIONS", "NO_ACTIVE_DROP_LOCATIONS", "FactoryLocation", f.Code, "At least one active drop location is required.");

        var seenLocCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var loc in activeLocations)
        {
            if (!seenLocCodes.Add(loc.Code))
                AddError("LOCATIONS", "DUPLICATE_LOCATION_CODE", "FactoryLocation", loc.Code, $"Duplicate location code '{loc.Code}'.");

            if (!GeoMath.IsValidCoordinate(loc.Latitude, loc.Longitude))
            {
                AddError("LOCATIONS", "INVALID_LOCATION_COORDS", "FactoryLocation", loc.Code, $"Location '{loc.Code}' has invalid GPS coordinates.");
                continue;
            }

            var distCenter = GeoMath.HaversineMeters(f.CenterLatitude, f.CenterLongitude, loc.Latitude, loc.Longitude);
            if (distCenter > f.GeofenceRadiusMeters)
                AddError("LOCATIONS", "LOCATION_OUTSIDE_GEOFENCE", "FactoryLocation", loc.Code, $"Location '{loc.Code}' is {distCenter:F1}m from center (limit {f.GeofenceRadiusMeters:F0}m).");
        }

        // 3. Road Network Graph & Geometry
        var activeNodes = snap.RoadNodes.Where(n => n.IsActive).ToList();
        var nodeMap = activeNodes.ToDictionary(n => n.Id, n => n);
        var activeEdges = snap.RoadEdges.Where(e => nodeMap.ContainsKey(e.StartNodeId) && nodeMap.ContainsKey(e.EndNodeId)).ToList();
        var openEdges = activeEdges.Where(e => e.RoadStatus == RoadStatus.Open).ToList();

        if (activeNodes.Count == 0)
            AddError("ROAD_NETWORK", "NO_ROAD_NODES", "FactoryRoadNode", f.Code, "Factory road network has no active nodes.");
        if (openEdges.Count == 0)
            AddError("ROAD_NETWORK", "NO_OPEN_ROAD_EDGES", "FactoryRoadEdge", f.Code, "Factory road network has no open navigable edges.");

        foreach (var node in activeNodes)
        {
            if (!GeoMath.IsValidCoordinate(node.Latitude, node.Longitude))
            {
                AddError("ROAD_NETWORK", "INVALID_NODE_COORDS", "FactoryRoadNode", node.NodeCode, $"Road node '{node.NodeCode}' has invalid GPS coordinates.");
                continue;
            }
            var d = GeoMath.HaversineMeters(f.CenterLatitude, f.CenterLongitude, node.Latitude, node.Longitude);
            if (d > f.GeofenceRadiusMeters)
                AddError("ROAD_NETWORK", "NODE_OUTSIDE_GEOFENCE", "FactoryRoadNode", node.NodeCode, $"Road node '{node.NodeCode}' lies outside factory geofence ({d:F1}m > {f.GeofenceRadiusMeters:F0}m).");
        }

        var undirectedAdj = activeNodes.ToDictionary(n => n.Id, _ => new HashSet<Guid>());
        var outgoingCount = activeNodes.ToDictionary(n => n.Id, _ => 0);

        foreach (var edge in activeEdges)
        {
            if (edge.StartNodeId == edge.EndNodeId)
            {
                AddError("ROAD_NETWORK", "EDGE_SELF_LOOP", "FactoryRoadEdge", edge.EdgeCode, $"Edge '{edge.EdgeCode}' starts and ends at the same node.");
                continue;
            }
            if (edge.DistanceMeters <= 0 || edge.SpeedLimitMps <= 0)
                AddError("ROAD_NETWORK", "INVALID_EDGE_METRICS", "FactoryRoadEdge", edge.EdgeCode, $"Edge '{edge.EdgeCode}' must have positive distance and speed limit.");

            var a = nodeMap[edge.StartNodeId];
            var b = nodeMap[edge.EndNodeId];
            var geodesic = GeoMath.HaversineMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
            if (geodesic > 5.0 && (edge.DistanceMeters < geodesic * 0.65 || edge.DistanceMeters > Math.Max(geodesic * 3.0, geodesic + 75.0)))
            {
                AddWarning("ROAD_NETWORK", "EDGE_DISTANCE_GEOMETRY_MISMATCH", "FactoryRoadEdge", edge.EdgeCode,
                    $"Edge '{edge.EdgeCode}' declared distance {edge.DistanceMeters:F1}m diverges from node geodesic {geodesic:F1}m.");
            }

            if (edge.RoadStatus == RoadStatus.Open)
            {
                undirectedAdj[edge.StartNodeId].Add(edge.EndNodeId);
                undirectedAdj[edge.EndNodeId].Add(edge.StartNodeId);
                outgoingCount[edge.StartNodeId]++;
                if (!edge.IsOneWay)
                    outgoingCount[edge.EndNodeId]++;
            }
        }

        // Connected components & isolated nodes on open road graph
        var visited = new HashSet<Guid>();
        var components = 0;
        var componentSizes = new List<(Guid RootId, int Size)>();

        foreach (var node in activeNodes)
        {
            if (visited.Contains(node.Id)) continue;
            components++;
            var queue = new Queue<Guid>();
            queue.Enqueue(node.Id);
            visited.Add(node.Id);
            var size = 0;

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                size++;
                foreach (var next in undirectedAdj[cur])
                {
                    if (visited.Add(next))
                        queue.Enqueue(next);
                }
            }
            componentSizes.Add((node.Id, size));
        }

        var disconnectedCount = 0;
        if (components > 1)
        {
            AddError("ROAD_NETWORK", "DISCONNECTED_ROAD_COMPONENTS", "FactoryRoadEdge", f.Code,
                $"Road network is partitioned into {components} disconnected components across active nodes.");
        }

        foreach (var node in activeNodes)
        {
            if (undirectedAdj[node.Id].Count == 0)
            {
                disconnectedCount++;
                AddError("ROAD_NETWORK", "ISOLATED_ROAD_NODE", "FactoryRoadNode", node.NodeCode,
                    $"Road node '{node.NodeCode}' has zero open connected edges.");
            }
            else if (outgoingCount[node.Id] == 0)
            {
                AddWarning("ROAD_NETWORK", "DEAD_END_ROAD_NODE", "FactoryRoadNode", node.NodeCode,
                    $"Road node '{node.NodeCode}' has no outgoing open edges (one-way sink).");
            }
        }

        // Location-to-road snapping proximity validation
        foreach (var loc in activeLocations)
        {
            if (openEdges.Count == 0 || !GeoMath.IsValidCoordinate(loc.Latitude, loc.Longitude)) continue;
            var minSegDist = double.MaxValue;
            foreach (var e in openEdges)
            {
                var nA = nodeMap[e.StartNodeId];
                var nB = nodeMap[e.EndNodeId];
                var proj = GeoMath.ProjectPointToSegment(loc.Latitude, loc.Longitude, nA.Latitude, nA.Longitude, nB.Latitude, nB.Longitude);
                if (proj.PerpendicularDistanceMeters < minSegDist)
                    minSegDist = proj.PerpendicularDistanceMeters;
            }

            if (minSegDist > OffNetworkThresholdMeters)
            {
                AddError("ROAD_NETWORK", "LOCATION_OFF_ROAD_NETWORK", "FactoryLocation", loc.Code,
                    $"Location '{loc.Code}' is {minSegDist:F1}m from nearest open road segment (max {OffNetworkThresholdMeters:F0}m).");
            }
        }

        // 4. MHE Types & Assets
        var activeTypes = snap.MheTypes.Where(t => t.IsActive).ToList();
        var typeById = snap.MheTypes.ToDictionary(t => t.Id);
        if (activeTypes.Count == 0)
            AddError("FLEET", "NO_ACTIVE_MHE_TYPES", "MheType", f.Code, "Factory has zero active MHE categories.");

        var operationalAssets = snap.MheAssets.Where(a => a.OperationalStatus == MheOperationalStatus.Operational).ToList();
        foreach (var asset in snap.MheAssets)
        {
            if (!typeById.TryGetValue(asset.MheTypeId, out var mt))
            {
                AddError("FLEET", "MISSING_MHE_TYPE_REFERENCE", "MheAsset", asset.AssetNumber, $"MHE asset '{asset.AssetNumber}' references missing MHE type.");
                continue;
            }
            if (asset.CapacityKg < mt.MinCapacityKg || asset.CapacityKg > mt.MaxCapacityKg)
            {
                AddError("FLEET", "ASSET_CAPACITY_OUT_OF_RANGE", "MheAsset", asset.AssetNumber,
                    $"Asset '{asset.AssetNumber}' capacity {asset.CapacityKg}kg falls outside {mt.Code} range [{mt.MinCapacityKg}..{mt.MaxCapacityKg}].");
            }
            if (asset.OperationalStatus != MheOperationalStatus.Operational && asset.AvailabilityStatus != MheAvailabilityStatus.Unavailable)
            {
                AddError("FLEET", "INCONSISTENT_ASSET_AVAILABILITY", "MheAsset", asset.AssetNumber,
                    $"Non-operational asset '{asset.AssetNumber}' must have UNAVAILABLE availability.");
            }
            if (asset.LastLatitude.HasValue && asset.LastLongitude.HasValue)
            {
                var dAsset = GeoMath.HaversineMeters(f.CenterLatitude, f.CenterLongitude, asset.LastLatitude.Value, asset.LastLongitude.Value);
                if (dAsset > f.GeofenceRadiusMeters)
                    AddWarning("FLEET", "ASSET_OUTSIDE_GEOFENCE", "MheAsset", asset.AssetNumber, $"Asset '{asset.AssetNumber}' last reported position is outside factory geofence.");
            }
        }

        foreach (var mt in activeTypes)
        {
            if (!operationalAssets.Any(a => a.MheTypeId == mt.Id))
                AddWarning("FLEET", "MHE_TYPE_NO_OPERATIONAL_ASSETS", "MheType", mt.Code, $"Active MHE type '{mt.Code}' currently has zero operational MHE units.");
        }

        // 5. Drivers & Qualifications
        var activeDriverIds = snap.DriverAssignments.Where(a => a.IsActive).Select(a => a.DriverId).ToHashSet();
        var validQuals = snap.DriverQualifications
            .Where(q => q.IsActive && activeDriverIds.Contains(q.DriverId))
            .ToList();

        var currentlyValidDriverIds = new HashSet<Guid>();
        foreach (var q in validQuals)
        {
            if (q.ValidFrom > utcNow || (q.ValidUntil.HasValue && q.ValidUntil.Value < utcNow))
            {
                AddWarning("DRIVERS", "INACTIVE_QUALIFICATION_WINDOW", "DriverQualification", q.CertificationCode,
                    $"Qualification '{q.CertificationCode}' is outside valid effective dates.");
            }
            else
            {
                currentlyValidDriverIds.Add(q.DriverId);
            }
        }

        foreach (var mt in activeTypes)
        {
            var qualifiedForType = validQuals.Any(q => q.MheTypeId == mt.Id && q.ValidFrom <= utcNow && (!q.ValidUntil.HasValue || q.ValidUntil.Value >= utcNow));
            if (!qualifiedForType)
                AddWarning("DRIVERS", "NO_QUALIFIED_DRIVER_FOR_MHE_TYPE", "MheType", mt.Code, $"MHE type '{mt.Code}' has no currently certified active factory driver.");
        }

        var errors = findings.Count(x => x.Severity == "ERROR");
        var warnings = findings.Count(x => x.Severity == "WARNING");

        return new FactoryDatasetValidationReportDto(
            f.Id,
            f.Code,
            f.Name,
            f.IsPilot,
            utcNow,
            IsReadyForOperations: errors == 0,
            ErrorsCount: errors,
            WarningsCount: warnings,
            TotalLocations: activeLocations.Count,
            PickupLocations: pickupCount,
            DropLocations: dropCount,
            TotalRoadNodes: activeNodes.Count,
            TotalRoadEdges: activeEdges.Count,
            OpenRoadEdges: openEdges.Count,
            ConnectedComponentCount: components,
            DisconnectedNodeCount: disconnectedCount,
            ActiveMheTypes: activeTypes.Count,
            OperationalMheAssets: operationalAssets.Count,
            QualifiedActiveDrivers: currentlyValidDriverIds.Count,
            Findings: findings);
    }
}
