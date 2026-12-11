using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence;

public static class MheCatalogSeeder
{
    private sealed record SeedTypeSpec(
        string Code,
        string Name,
        string Description,
        decimal MinCapacityKg,
        decimal MaxCapacityKg,
        double DefaultSpeedMps,
        string IconKey);

    private static readonly SeedTypeSpec[] MheTypeSpecs =
    [
        new("FORKLIFT", "Forklift", "Counterbalance industrial forklift for heavy pallet and crate handling.", 1000m, 10000m, 3.5, "forklift"),
        new("BOPT", "BOPT", "Battery operated pallet truck for floor staging and rapid dock movement.", 500m, 3000m, 2.5, "pallet-truck"),
        new("HIGH_REACH", "High Reach", "High-reach truck for elevated warehouse racking and retrieval.", 500m, 2500m, 3.0, "reach-truck"),
        new("TOW_TRUCK", "Tow Truck", "Heavy yard tow truck for trailer and bulk carrier haulage.", 1500m, 10000m, 3.0, "forklift"),
        new("OTHERS", "Others", "Specialized auxiliary material handling equipment.", 500m, 5000m, 2.5, "forklift")
    ];

    private static readonly HashSet<string> LegacyDummyFactoryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "1",
        "2",
        "3",
        "4"
    };

    private static readonly HashSet<string> LegacyDeprecatedTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ORDER_PICKER",
        "PALLET_JACK",
        "SIDE_LOADER",
        "WALKIE_STACKER",
        "TUGGER",
        "STACKER"
    };

    private static readonly (string Suffix, string Name, LocationType Type, double Latitude, double Longitude)[] PlaceSpecs =
    [
        ("01", "SCRAP YD", LocationType.Staging, 13.098745, 79.902582),
        ("02", "RI ENG YD", LocationType.Staging, 13.099076, 79.905817),
        ("03", "HEX YD 2", LocationType.Staging, 13.098770, 79.903700),
        ("04", "PT YD", LocationType.Staging, 13.098761, 79.904062),
        ("05", "HEX FG", LocationType.Staging, 13.097007, 79.901743),
        ("06", "OHT FG", LocationType.Staging, 13.095743, 79.902988),
        ("07", "TIRE YD", LocationType.Staging, 13.096329, 79.905595),
        ("08", "FUEL YD", LocationType.Staging, 13.095911, 79.906684),
        ("09", "BODY YD", LocationType.Staging, 13.095472, 79.907421),
        ("10", "AMT", LocationType.AssemblyLine, 13.099123, 79.903517),
        ("11", "BHL", LocationType.AssemblyLine, 13.097251, 79.904351),
        ("12", "ATP", LocationType.AssemblyLine, 13.095548, 79.906360),
        ("13", "AFM", LocationType.AssemblyLine, 13.094473, 79.907616),
        ("14", "PT DOCK", LocationType.Dock, 13.099108, 79.904163),
        ("15", "SFO DOCK", LocationType.Dock, 13.099096, 79.904663),
        ("16", "HEX LSC2 DOCK", LocationType.Dock, 13.098682, 79.906216),
        ("17", "RI LSC1 DOCK", LocationType.Dock, 13.094099, 79.905890),
        ("18", "ILC H2K (North)", LocationType.Warehouse, 13.099084, 79.905179),
        ("19", "HEX LSC 3", LocationType.Warehouse, 13.098278, 79.903320),
        ("20", "LSC 4", LocationType.Warehouse, 13.097241, 79.902002),
        ("21", "ILC H2K (West)", LocationType.Warehouse, 13.096675, 79.902605),
        ("22", "ILC H2K (East)", LocationType.Warehouse, 13.096629, 79.905800),
        ("23", "HYD OIL", LocationType.Staging, 13.096272, 79.902747),
        ("24", "LPG", LocationType.Staging, 13.096257, 79.903402),
        ("25", "TOOLS", LocationType.Staging, 13.096323, 79.904898),
        ("26", "Hourly Patrol, Whistle", LocationType.Staging, 13.099093, 79.906944),
        ("27", "PT Warehouse", LocationType.Warehouse, 13.099269, 79.903978),
        ("28", "Paint Shop", LocationType.AssemblyLine, 13.095933, 79.903570),
        ("29", "Bay-1", LocationType.Bay, 13.097184, 79.906012),
        ("30", "Bay-2", LocationType.Bay, 13.097167, 79.905741),
        ("31", "Bay-3", LocationType.Bay, 13.097173, 79.905481),
        ("32", "Bay-4", LocationType.Bay, 13.097832, 79.905168),
        ("33", "Bay-5", LocationType.Bay, 13.097825, 79.904907),
        ("34", "Bay-6", LocationType.Bay, 13.097053, 79.904054),
        ("35", "Bay-7", LocationType.Bay, 13.097053, 79.903855),
        ("36", "Bay-8", LocationType.Bay, 13.097048, 79.903632),
        ("37", "Bay-9", LocationType.Bay, 13.097044, 79.903475),
        ("38", "Bay-10", LocationType.Bay, 13.097044, 79.903284),
        ("39", "Bay-12", LocationType.Bay, 13.097100, 79.902820),
        ("40", "New Shipment", LocationType.Dock, 13.095601, 79.903118),
        ("41", "Old Shipment", LocationType.Dock, 13.094468, 79.907122),
        ("42", "PT Supermarket", LocationType.Staging, 13.098084, 79.903875),
        ("43", "LSC-1", LocationType.Warehouse, 13.094698, 79.905812),
        ("44", "LSC-2", LocationType.Warehouse, 13.098411, 79.906035),
        ("45", "LSC-3", LocationType.Warehouse, 13.098146, 79.903448),
        ("46", "LSC-4", LocationType.Warehouse, 13.097115, 79.902643)
    ];

    private const double CampusCenterLat = 13.09715;
    private const double CampusCenterLon = 79.90455;

    private static bool IsOutsidePlantCampus(double lat, double lon) =>
        GeoMath.HaversineMeters(CampusCenterLat, CampusCenterLon, lat, lon) > 5000.0;

    public static async Task SeedAsync(MheDbContext db, CancellationToken ct = default)
    {
        var utcNow = DateTimeOffset.UtcNow;

        await DeactivateDummyFactoriesAndAssetsAsync(db, utcNow, ct);

        var realAssetNumbers = PlantFleetCatalog.Vehicles
            .Select(v => v.EquipNumber)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var vehiclesByFactory = PlantFleetCatalog.Vehicles
            .GroupBy(v => v.FactoryCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var facSpec in PlantFleetCatalog.Factories)
        {
            var factory = await db.Factories
                .IgnoreQueryFilters()
                .Include(f => f.DispatchConfig)
                .FirstOrDefaultAsync(f => f.Code == facSpec.Code, ct);

            if (factory is null)
            {
                factory = new Factory
                {
                    Code = facSpec.Code,
                    Name = facSpec.Name,
                    Timezone = "UTC",
                    CenterLatitude = CampusCenterLat,
                    CenterLongitude = CampusCenterLon,
                    GeofenceRadiusMeters = 5000,
                    IsActive = true,
                    IsPilot = false,
                    CreatedAt = utcNow
                };
                db.Factories.Add(factory);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                var changed = false;
                if (!factory.IsActive)
                {
                    factory.IsActive = true;
                    changed = true;
                }
                if (!string.Equals(factory.Name, facSpec.Name, StringComparison.Ordinal))
                {
                    factory.Name = facSpec.Name;
                    changed = true;
                }
                if (IsOutsidePlantCampus(factory.CenterLatitude, factory.CenterLongitude))
                {
                    factory.CenterLatitude = CampusCenterLat;
                    factory.CenterLongitude = CampusCenterLon;
                    changed = true;
                }
                if (factory.GeofenceRadiusMeters < 5000)
                {
                    factory.GeofenceRadiusMeters = 5000;
                    changed = true;
                }
                if (changed)
                {
                    await db.SaveChangesAsync(ct);
                }
            }

            if (factory.DispatchConfig is null)
            {
                db.FactoryDispatchConfigs.Add(new FactoryDispatchConfig
                {
                    FactoryId = factory.Id,
                    InitialRadiusMeters = 100,
                    RadiusIncrementMeters = 100,
                    ExpansionIntervalSeconds = 13,
                    MaxRadiusMeters = 2000,
                    DriverHeartbeatTtlSeconds = 86400,
                    PickupGeofenceRadiusMeters = 20.0,
                    DeliveryGeofenceRadiusMeters = 20.0,
                    ArrivalMaxGpsAccuracyMeters = 100.0,
                    ArrivalMaxGpsAgeSeconds = 120.0,
                    UpdatedAt = utcNow
                });
                await db.SaveChangesAsync(ct);
            }
            else
            {
                var cfgDirty = false;
                if (factory.DispatchConfig.DriverHeartbeatTtlSeconds < 86400)
                {
                    factory.DispatchConfig.DriverHeartbeatTtlSeconds = 86400;
                    cfgDirty = true;
                }
                if (Math.Abs(factory.DispatchConfig.PickupGeofenceRadiusMeters - 20.0) > 0.01)
                {
                    factory.DispatchConfig.PickupGeofenceRadiusMeters = 20.0;
                    cfgDirty = true;
                }
                if (Math.Abs(factory.DispatchConfig.DeliveryGeofenceRadiusMeters - 20.0) > 0.01)
                {
                    factory.DispatchConfig.DeliveryGeofenceRadiusMeters = 20.0;
                    cfgDirty = true;
                }
                if (cfgDirty)
                {
                    factory.DispatchConfig.UpdatedAt = utcNow;
                    await db.SaveChangesAsync(ct);
                }
            }

            var factoryLocations = await EnsureLocationsAndRoadGraphAsync(db, factory, ct);

            var facVehicles = vehiclesByFactory.GetValueOrDefault(facSpec.Code, []);
            var usedTypeCodes = facVehicles
                .Select(v => v.MheTypeCode)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var typeMap = await EnsureMheTypesAsync(db, factory.Id, usedTypeCodes, ct);

            await SyncFactoryVehiclesAndDriversAsync(
                db,
                factory,
                facVehicles,
                realAssetNumbers,
                typeMap,
                factoryLocations,
                utcNow,
                ct);
        }

        await NormalizeLegacyLocationLabelsAsync(db, ct);
    }

    private static async Task NormalizeLegacyLocationLabelsAsync(MheDbContext db, CancellationToken ct)
    {
        var dirty = false;

        var legacyBookingLocs = await db.BookingLocations
            .IgnoreQueryFilters()
            .Where(l => l.Label.ToLower() == "pain shop")
            .ToListAsync(ct);

        foreach (var bl in legacyBookingLocs)
        {
            bl.Label = "Paint Shop";
            dirty = true;
        }

        if (dirty)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task DeactivateDummyFactoriesAndAssetsAsync(
        MheDbContext db,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        var dummyFactories = await db.Factories
            .IgnoreQueryFilters()
            .Where(f => LegacyDummyFactoryCodes.Contains(f.Code))
            .ToListAsync(ct);

        if (dummyFactories.Count == 0)
        {
            return;
        }

        var dummyFactoryIds = dummyFactories.Select(f => f.Id).ToList();
        var dirty = false;

        foreach (var df in dummyFactories)
        {
            if (df.IsActive)
            {
                df.IsActive = false;
                dirty = true;
            }
        }

        var dummyTypes = await db.MheTypes
            .IgnoreQueryFilters()
            .Where(t => dummyFactoryIds.Contains(t.FactoryId) && t.IsActive)
            .ToListAsync(ct);
        foreach (var dt in dummyTypes)
        {
            dt.IsActive = false;
            dirty = true;
        }

        var dummyAssets = await db.MheAssets
            .IgnoreQueryFilters()
            .Where(a => dummyFactoryIds.Contains(a.FactoryId) && a.OperationalStatus != MheOperationalStatus.Retired)
            .ToListAsync(ct);
        foreach (var da in dummyAssets)
        {
            da.OperationalStatus = MheOperationalStatus.Retired;
            da.AvailabilityStatus = MheAvailabilityStatus.Unavailable;
            da.CurrentBookingId = null;
            da.UpdatedAt = utcNow;
            dirty = true;
        }

        var dummyAssignments = await db.DriverFactoryAssignments
            .IgnoreQueryFilters()
            .Where(a => dummyFactoryIds.Contains(a.FactoryId) && a.IsActive)
            .ToListAsync(ct);
        foreach (var a in dummyAssignments)
        {
            a.IsActive = false;
            dirty = true;
        }

        var dummyQuals = await db.DriverQualifications
            .IgnoreQueryFilters()
            .Where(q => dummyFactoryIds.Contains(q.FactoryId) && q.IsActive)
            .ToListAsync(ct);
        foreach (var q in dummyQuals)
        {
            q.IsActive = false;
            dirty = true;
        }

        var dummyAvails = await db.DriverAvailabilities
            .IgnoreQueryFilters()
            .Where(a => dummyFactoryIds.Contains(a.FactoryId) && (a.Status != DriverAvailabilityStatus.Offline || a.IsOnline || a.CurrentMheAssetId != null))
            .ToListAsync(ct);
        foreach (var av in dummyAvails)
        {
            av.Status = DriverAvailabilityStatus.Offline;
            av.IsOnline = false;
            av.CurrentMheAssetId = null;
            av.CurrentBookingId = null;
            av.UpdatedAt = utcNow;
            dirty = true;
        }

        var dummyDriverIds = dummyAssignments.Select(a => a.DriverId).Distinct().ToList();
        if (dummyDriverIds.Count > 0)
        {
            var dummyDrivers = await db.Drivers
                .Where(d => dummyDriverIds.Contains(d.Id) && d.IsActive)
                .ToListAsync(ct);
            foreach (var dd in dummyDrivers)
            {
                dd.IsActive = false;
                dirty = true;
            }
        }

        if (dirty)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static async Task<Dictionary<string, MheType>> EnsureMheTypesAsync(
        MheDbContext db,
        Guid factoryId,
        HashSet<string> usedTypeCodes,
        CancellationToken ct)
    {
        var existing = (await db.MheTypes
            .IgnoreQueryFilters()
            .Where(t => t.FactoryId == factoryId)
            .ToListAsync(ct))
            .ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);

        var dirty = false;

        foreach (var ts in MheTypeSpecs)
        {
            var shouldBeActive = usedTypeCodes.Contains(ts.Code);
            if (existing.TryGetValue(ts.Code, out var found))
            {
                if (found.IsActive != shouldBeActive
                    || found.Name != ts.Name
                    || found.Description != ts.Description
                    || found.MaxCapacityKg != ts.MaxCapacityKg
                    || found.IconKey != ts.IconKey)
                {
                    found.IsActive = shouldBeActive;
                    found.Name = ts.Name;
                    found.Description = ts.Description;
                    found.MinCapacityKg = ts.MinCapacityKg;
                    found.MaxCapacityKg = ts.MaxCapacityKg;
                    found.DefaultSpeedMps = ts.DefaultSpeedMps;
                    found.IconKey = ts.IconKey;
                    dirty = true;
                }
                continue;
            }

            if (!shouldBeActive)
            {
                continue;
            }

            var entity = new MheType
            {
                FactoryId = factoryId,
                Code = ts.Code,
                Name = ts.Name,
                Description = ts.Description,
                MinCapacityKg = ts.MinCapacityKg,
                MaxCapacityKg = ts.MaxCapacityKg,
                DefaultSpeedMps = ts.DefaultSpeedMps,
                IconKey = ts.IconKey,
                IsActive = true
            };
            db.MheTypes.Add(entity);
            existing[ts.Code] = entity;
            dirty = true;
        }

        foreach (var existingType in existing.Values)
        {
            if ((LegacyDeprecatedTypeCodes.Contains(existingType.Code) || !usedTypeCodes.Contains(existingType.Code))
                && existingType.IsActive)
            {
                existingType.IsActive = false;
                dirty = true;
            }
        }

        if (dirty)
        {
            await db.SaveChangesAsync(ct);
        }

        return existing;
    }

    private static async Task<IReadOnlyList<FactoryLocation>> EnsureLocationsAndRoadGraphAsync(
        MheDbContext db,
        Factory factory,
        CancellationToken ct)
    {
        var existingLocations = await db.FactoryLocations
            .IgnoreQueryFilters()
            .Where(l => l.FactoryId == factory.Id)
            .ToListAsync(ct);

        var locDirty = false;
        var expectedLocCodes = PlaceSpecs
            .Select(ps => $"F{factory.Code}-{ps.Suffix}")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var loc in existingLocations)
        {
            if (!expectedLocCodes.Contains(loc.Code) && loc.IsActive)
            {
                loc.IsActive = false;
                loc.IsPickupAllowed = false;
                loc.IsDropAllowed = false;
                locDirty = true;
            }
        }

        var existingLocMap = existingLocations.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var ps in PlaceSpecs)
        {
            var code = $"F{factory.Code}-{ps.Suffix}";
            if (existingLocMap.TryGetValue(code, out var existingLoc))
            {
                if (!string.Equals(existingLoc.Name, ps.Name, StringComparison.Ordinal)
                    || existingLoc.LocationType != ps.Type
                    || Math.Abs(existingLoc.Latitude - ps.Latitude) > 0.000001
                    || Math.Abs(existingLoc.Longitude - ps.Longitude) > 0.000001
                    || !existingLoc.IsActive
                    || !existingLoc.IsPickupAllowed
                    || !existingLoc.IsDropAllowed)
                {
                    existingLoc.Name = ps.Name;
                    existingLoc.LocationType = ps.Type;
                    existingLoc.Latitude = ps.Latitude;
                    existingLoc.Longitude = ps.Longitude;
                    existingLoc.IsActive = true;
                    existingLoc.IsPickupAllowed = true;
                    existingLoc.IsDropAllowed = true;
                    locDirty = true;
                }
                continue;
            }

            var createdLoc = new FactoryLocation
            {
                FactoryId = factory.Id,
                Code = code,
                Name = ps.Name,
                LocationType = ps.Type,
                ZoneName = "Factory Yard",
                Latitude = ps.Latitude,
                Longitude = ps.Longitude,
                IsPickupAllowed = true,
                IsDropAllowed = true,
                IsActive = true
            };
            db.FactoryLocations.Add(createdLoc);
            existingLocMap[code] = createdLoc;
            existingLocations.Add(createdLoc);
            locDirty = true;
        }
        if (locDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        var existingNodes = (await db.FactoryRoadNodes
            .IgnoreQueryFilters()
            .Where(n => n.FactoryId == factory.Id)
            .ToListAsync(ct))
            .ToDictionary(n => n.NodeCode, StringComparer.OrdinalIgnoreCase);

        var expectedNodeCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nodeDirty = false;

        FactoryRoadNode UpsertNode(string nodeCode, string name, RoadNodeType nodeType, double nodeLat, double nodeLon)
        {
            expectedNodeCodes.Add(nodeCode);
            if (!existingNodes.TryGetValue(nodeCode, out var node))
            {
                node = new FactoryRoadNode
                {
                    FactoryId = factory.Id,
                    NodeCode = nodeCode,
                    Name = name,
                    NodeType = nodeType,
                    Latitude = nodeLat,
                    Longitude = nodeLon,
                    IsRestrictedZone = false,
                    IsActive = true
                };
                db.FactoryRoadNodes.Add(node);
                existingNodes[nodeCode] = node;
                nodeDirty = true;
            }
            else if (!string.Equals(node.Name, name, StringComparison.Ordinal)
                || node.NodeType != nodeType
                || Math.Abs(node.Latitude - nodeLat) > 0.000001
                || Math.Abs(node.Longitude - nodeLon) > 0.000001
                || !node.IsActive
                || node.IsRestrictedZone)
            {
                node.Name = name;
                node.NodeType = nodeType;
                node.Latitude = nodeLat;
                node.Longitude = nodeLon;
                node.IsActive = true;
                node.IsRestrictedZone = false;
                nodeDirty = true;
            }
            return node;
        }

        var placeNodes = new List<FactoryRoadNode>(PlaceSpecs.Length);
        foreach (var ps in PlaceSpecs)
        {
            placeNodes.Add(UpsertNode($"F{factory.Code}-RN-{ps.Suffix}", ps.Name, RoadNodeType.StationEntry, ps.Latitude, ps.Longitude));
        }

        var roadNodePolylines = new Dictionary<string, List<FactoryRoadNode>>(StringComparer.OrdinalIgnoreCase);
        var allRoadNodes = new List<FactoryRoadNode>(120);
        foreach (var road in PlantRoadNetworkCatalog.Roads)
        {
            var pts = new List<FactoryRoadNode>(road.Points.Count);
            for (var pIdx = 0; pIdx < road.Points.Count; pIdx++)
            {
                var pt = road.Points[pIdx];
                var nodeCode = $"F{factory.Code}-RN-{road.RoadId}-{pIdx + 1:D2}";
                var rNode = UpsertNode(nodeCode, $"{road.Name} #{pIdx + 1}", RoadNodeType.Intersection, pt.Latitude, pt.Longitude);
                pts.Add(rNode);
                allRoadNodes.Add(rNode);
            }
            roadNodePolylines[road.RoadId] = pts;
        }

        foreach (var kv in existingNodes)
        {
            if (!expectedNodeCodes.Contains(kv.Key) && kv.Value.IsActive)
            {
                kv.Value.IsActive = false;
                nodeDirty = true;
            }
        }

        if (nodeDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        var existingEdgeList = await db.FactoryRoadEdges
            .IgnoreQueryFilters()
            .Where(e => e.FactoryId == factory.Id)
            .ToListAsync(ct);
        var existingEdgeMap = existingEdgeList.ToDictionary(e => e.EdgeCode, StringComparer.OrdinalIgnoreCase);

        var expectedEdgeCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var edgeDirty = false;

        void UpsertOpenUnrestrictedEdge(string edgeCode, FactoryRoadNode a, FactoryRoadNode b, RoadType roadType)
        {
            if (a.Id == b.Id) return;
            expectedEdgeCodes.Add(edgeCode);
            var dist = Math.Max(0.5, GeoMath.HaversineMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude));

            if (existingEdgeMap.TryGetValue(edgeCode, out var existingEdge))
            {
                if (existingEdge.StartNodeId != a.Id
                    || existingEdge.EndNodeId != b.Id
                    || Math.Abs(existingEdge.DistanceMeters - dist) > 0.25
                    || existingEdge.RoadType != roadType
                    || existingEdge.IsOneWay
                    || existingEdge.RoadStatus != RoadStatus.Open
                    || existingEdge.IsRestrictedZone
                    || existingEdge.AllowedMheTypeCodesJson is not null)
                {
                    existingEdge.StartNodeId = a.Id;
                    existingEdge.EndNodeId = b.Id;
                    existingEdge.DistanceMeters = dist;
                    existingEdge.RoadType = roadType;
                    existingEdge.IsOneWay = false;
                    existingEdge.RoadStatus = RoadStatus.Open;
                    existingEdge.IsRestrictedZone = false;
                    existingEdge.AllowedMheTypeCodesJson = null;
                    existingEdge.SpeedLimitMps = 4.0;
                    edgeDirty = true;
                }
            }
            else
            {
                var created = new FactoryRoadEdge
                {
                    FactoryId = factory.Id,
                    StartNodeId = a.Id,
                    EndNodeId = b.Id,
                    EdgeCode = edgeCode,
                    DistanceMeters = dist,
                    RoadType = roadType,
                    IsOneWay = false,
                    RoadStatus = RoadStatus.Open,
                    IsRestrictedZone = false,
                    AllowedMheTypeCodesJson = null,
                    SpeedLimitMps = 4.0
                };
                db.FactoryRoadEdges.Add(created);
                existingEdgeMap[edgeCode] = created;
                edgeDirty = true;
            }
        }

        // 1. Real plant roads R01-R09 (all bidirectional, open, no truck zone restrictions)
        foreach (var road in PlantRoadNetworkCatalog.Roads)
        {
            var pts = roadNodePolylines[road.RoadId];
            for (var sIdx = 0; sIdx + 1 < pts.Count; sIdx++)
            {
                UpsertOpenUnrestrictedEdge(
                    $"F{factory.Code}-RE-{road.RoadId}-S{sIdx + 1:D2}",
                    pts[sIdx],
                    pts[sIdx + 1],
                    RoadType.MainAisle);
            }
        }

        // 2. Road-to-road intersection connectors
        for (var jIdx = 0; jIdx < PlantRoadNetworkCatalog.Junctions.Length; jIdx++)
        {
            var j = PlantRoadNetworkCatalog.Junctions[jIdx];
            var nodeA = roadNodePolylines[j.RoadA][j.PointIndexA];
            var nodeB = roadNodePolylines[j.RoadB][j.PointIndexB];
            UpsertOpenUnrestrictedEdge($"F{factory.Code}-RE-J-{jIdx + 1:D2}", nodeA, nodeB, RoadType.CrossAisle);
        }

        // 3. Connect each of the 46 station bays to its single nearest point on R01-R09 (degree-1 spur: zero building shortcuts)
        for (var pIdx = 0; pIdx < placeNodes.Count; pIdx++)
        {
            var stNode = placeNodes[pIdx];
            var nearestRoadNode = allRoadNodes
                .OrderBy(rn => GeoMath.HaversineMeters(stNode.Latitude, stNode.Longitude, rn.Latitude, rn.Longitude))
                .First();
            UpsertOpenUnrestrictedEdge($"F{factory.Code}-RE-ST-{PlaceSpecs[pIdx].Suffix}", stNode, nearestRoadNode, RoadType.DockApron);
        }

        var seededEdgePrefix = $"F{factory.Code}-RE-";
        var obsoleteEdges = existingEdgeList
            .Where(e => !expectedEdgeCodes.Contains(e.EdgeCode)
                && e.EdgeCode.StartsWith(seededEdgePrefix, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (obsoleteEdges.Count > 0)
        {
            var obsIds = obsoleteEdges.Select(e => e.Id).ToList();
            var usedInLocations = await db.DriverLocations
                .IgnoreQueryFilters()
                .Where(l => l.MatchedEdgeId.HasValue && obsIds.Contains(l.MatchedEdgeId.Value))
                .Select(l => l.MatchedEdgeId!.Value)
                .ToListAsync(ct);
            var usedInDeviations = await db.RouteDeviationEvents
                .IgnoreQueryFilters()
                .Where(d => d.MatchedEdgeId.HasValue && obsIds.Contains(d.MatchedEdgeId.Value))
                .Select(d => d.MatchedEdgeId!.Value)
                .ToListAsync(ct);
            var referencedIds = usedInLocations.Concat(usedInDeviations).ToHashSet();

            foreach (var obs in obsoleteEdges)
            {
                if (referencedIds.Contains(obs.Id))
                {
                    if (obs.RoadStatus != RoadStatus.Closed)
                    {
                        obs.RoadStatus = RoadStatus.Closed;
                        edgeDirty = true;
                    }
                }
                else
                {
                    db.FactoryRoadEdges.Remove(obs);
                    edgeDirty = true;
                }
            }
        }

        if (edgeDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        return existingLocations.Where(l => l.IsActive).ToList();
    }

    private static FactoryLocation? ResolveHomeLocation(string bay, IReadOnlyList<FactoryLocation> locations)
    {
        if (locations.Count == 0) return null;
        var norm = bay.Trim().ToUpperInvariant();
        string? targetName = norm switch
        {
            "WH" => "PT Warehouse",
            "BAY 1" => "Bay-1",
            "BAY 2" => "Bay-2",
            "BAY 3" => "Bay-3",
            "BAY 4" => "Bay-4",
            "BAY 5" => "Bay-5",
            "BAY 6" => "Bay-6",
            "BAY 7" => "Bay-7",
            "BAY 8" => "Bay-8",
            "BAY 9" => "Bay-9",
            "BAY 10" => "Bay-10",
            "BAY 12" or "12" or "BAY 12 YARD" => "Bay-12",
            "PAINT PLANT" or "PAINTSHOP" => "Paint Shop",
            "LSC-1" or "LSC1" or "LSC - 1" => "LSC-1",
            "LSC-2" => "LSC-2",
            "LSC-3" => "LSC-3",
            "LSC-4" => "LSC-4",
            "OHT" or "OHT LOGISTICS" => "OHT FG",
            "ENGINE YARD" => "RI ENG YD",
            "SHIPMENT" or "EXT WH" => "New Shipment",
            "TOOL ROOM" => "TOOLS",
            "SCRAP YARD" => "SCRAP YD",
            _ => null
        };
        return targetName is null
            ? locations.FirstOrDefault(l => string.Equals(l.Name, "PT Warehouse", StringComparison.OrdinalIgnoreCase))
            : locations.FirstOrDefault(l => string.Equals(l.Name, targetName, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task SyncFactoryVehiclesAndDriversAsync(
        MheDbContext db,
        Factory factory,
        IReadOnlyList<PlantFleetCatalog.PlantVehicleDef> vehicles,
        HashSet<string> allRealEquipNumbers,
        Dictionary<string, MheType> typeMap,
        IReadOnlyList<FactoryLocation> locations,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        var facAssetsList = await db.MheAssets
            .IgnoreQueryFilters()
            .Where(a => a.FactoryId == factory.Id)
            .ToListAsync(ct);
        var facAssetMap = facAssetsList.ToDictionary(a => a.AssetNumber, StringComparer.OrdinalIgnoreCase);

        // Also check global asset numbers in case a vehicle moved factories
        var vehicleNums = vehicles.Select(v => v.EquipNumber).ToList();
        var globalAssetsMap = (await db.MheAssets
            .IgnoreQueryFilters()
            .Where(a => vehicleNums.Contains(a.AssetNumber))
            .ToListAsync(ct))
            .ToDictionary(a => a.AssetNumber, StringComparer.OrdinalIgnoreCase);

        var assetsDirty = false;
        foreach (var existingAsset in facAssetsList)
        {
            if (!allRealEquipNumbers.Contains(existingAsset.AssetNumber) && existingAsset.OperationalStatus != MheOperationalStatus.Retired)
            {
                existingAsset.OperationalStatus = MheOperationalStatus.Retired;
                existingAsset.AvailabilityStatus = MheAvailabilityStatus.Unavailable;
                existingAsset.CurrentBookingId = null;
                existingAsset.UpdatedAt = utcNow;
                assetsDirty = true;
            }
        }

        var syncedAssets = new List<(PlantFleetCatalog.PlantVehicleDef Spec, MheType Type, MheAsset Asset)>(vehicles.Count);

        foreach (var v in vehicles)
        {
            var mheType = typeMap[v.MheTypeCode];
            var homeLoc = ResolveHomeLocation(v.Bay, locations);
            var initLat = homeLoc?.Latitude ?? factory.CenterLatitude;
            var initLon = homeLoc?.Longitude ?? factory.CenterLongitude;

            var attrsJson = JsonSerializer.Serialize(new
            {
                assignedTo = v.AssignedTo,
                supervisor = v.Supervisor,
                bay = v.Bay,
                deviceImei = v.DeviceImei,
                yearMf = v.YearMf,
                movingType = v.MovingType,
                make = v.Make,
                machineModel = v.MachineModel,
                capacityName = v.CapacityName,
                vsm = v.Vsm,
                nomenclature = v.Nomenclature,
                inTime = v.InTime,
                outTime = v.OutTime,
                lastUpdatedTime = v.LastUpdatedTime
            });

            if (!facAssetMap.TryGetValue(v.EquipNumber, out var asset) && !globalAssetsMap.TryGetValue(v.EquipNumber, out asset))
            {
                asset = new MheAsset
                {
                    FactoryId = factory.Id,
                    MheTypeId = mheType.Id,
                    AssetNumber = v.EquipNumber,
                    CapacityKg = v.CapacityKg,
                    OperationalStatus = MheOperationalStatus.Operational,
                    AvailabilityStatus = MheAvailabilityStatus.Available,
                    HomeLocationId = homeLoc?.Id,
                    LastLatitude = initLat,
                    LastLongitude = initLon,
                    AttributesJson = attrsJson,
                    UpdatedAt = utcNow
                };
                db.MheAssets.Add(asset);
                assetsDirty = true;
            }
            else
            {
                var dirty = false;
                if (asset.FactoryId != factory.Id)
                {
                    asset.FactoryId = factory.Id;
                    dirty = true;
                }
                if (asset.MheTypeId != mheType.Id)
                {
                    asset.MheTypeId = mheType.Id;
                    dirty = true;
                }
                if (asset.CapacityKg != v.CapacityKg)
                {
                    asset.CapacityKg = v.CapacityKg;
                    dirty = true;
                }
                if (asset.OperationalStatus == MheOperationalStatus.Retired)
                {
                    asset.OperationalStatus = MheOperationalStatus.Operational;
                    if (asset.CurrentBookingId is null)
                    {
                        asset.AvailabilityStatus = MheAvailabilityStatus.Available;
                    }
                    dirty = true;
                }
                if (asset.HomeLocationId != homeLoc?.Id)
                {
                    asset.HomeLocationId = homeLoc?.Id;
                    dirty = true;
                }
                if (!asset.LastLatitude.HasValue || !asset.LastLongitude.HasValue
                    || IsOutsidePlantCampus(asset.LastLatitude.Value, asset.LastLongitude.Value))
                {
                    asset.LastLatitude = initLat;
                    asset.LastLongitude = initLon;
                    dirty = true;
                }
                if (!string.Equals(asset.AttributesJson, attrsJson, StringComparison.Ordinal))
                {
                    asset.AttributesJson = attrsJson;
                    dirty = true;
                }
                if (dirty)
                {
                    asset.UpdatedAt = utcNow;
                    assetsDirty = true;
                }
            }

            syncedAssets.Add((v, mheType, asset));
        }

        if (assetsDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        // Batch sync operator slots for each real vehicle
        var driverCodes = vehicles.Select(v => $"OP-{v.EquipNumber}").ToList();
        var existingDrivers = (await db.Drivers
            .Where(d => driverCodes.Contains(d.DriverCode))
            .ToListAsync(ct))
            .ToDictionary(d => d.DriverCode, StringComparer.OrdinalIgnoreCase);

        var drvDirty = false;
        foreach (var (v, _, _) in syncedAssets)
        {
            var code = $"OP-{v.EquipNumber}";
            var displayName = !string.IsNullOrWhiteSpace(v.AssignedTo)
                ? v.AssignedTo
                : $"Operator {v.EquipNumber}";

            if (!existingDrivers.TryGetValue(code, out var driver))
            {
                driver = new Driver
                {
                    DriverCode = code,
                    DisplayName = displayName,
                    BadgeNumber = v.EquipNumber,
                    IsActive = true,
                    CreatedAt = utcNow
                };
                db.Drivers.Add(driver);
                existingDrivers[code] = driver;
                drvDirty = true;
            }
            else
            {
                if (!driver.IsActive)
                {
                    driver.IsActive = true;
                    drvDirty = true;
                }
                if (!string.Equals(driver.DisplayName, displayName, StringComparison.Ordinal))
                {
                    driver.DisplayName = displayName;
                    drvDirty = true;
                }
                if (!string.Equals(driver.BadgeNumber, v.EquipNumber, StringComparison.Ordinal))
                {
                    driver.BadgeNumber = v.EquipNumber;
                    drvDirty = true;
                }
            }
        }
        if (drvDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        var driverIds = existingDrivers.Values.Select(d => d.Id).ToList();

        var existingAssignments = (await db.DriverFactoryAssignments
            .IgnoreQueryFilters()
            .Where(a => a.FactoryId == factory.Id && driverIds.Contains(a.DriverId))
            .ToListAsync(ct))
            .ToDictionary(a => a.DriverId);

        var existingQuals = (await db.DriverQualifications
            .IgnoreQueryFilters()
            .Where(q => q.FactoryId == factory.Id && driverIds.Contains(q.DriverId))
            .ToListAsync(ct))
            .GroupBy(q => (q.DriverId, q.MheTypeId))
            .ToDictionary(g => g.Key, g => g.First());

        var existingAvails = (await db.DriverAvailabilities
            .IgnoreQueryFilters()
            .Where(a => a.FactoryId == factory.Id && driverIds.Contains(a.DriverId))
            .ToListAsync(ct))
            .ToDictionary(a => a.DriverId);

        var linkDirty = false;
        foreach (var (v, mheType, asset) in syncedAssets)
        {
            var driver = existingDrivers[$"OP-{v.EquipNumber}"];

            if (!existingAssignments.TryGetValue(driver.Id, out var assign))
            {
                db.DriverFactoryAssignments.Add(new DriverFactoryAssignment
                {
                    DriverId = driver.Id,
                    FactoryId = factory.Id,
                    IsPrimary = true,
                    IsActive = true,
                    AssignedAt = utcNow
                });
                linkDirty = true;
            }
            else if (!assign.IsActive)
            {
                assign.IsActive = true;
                linkDirty = true;
            }

            if (!existingQuals.TryGetValue((driver.Id, mheType.Id), out var qual))
            {
                db.DriverQualifications.Add(new DriverQualification
                {
                    DriverId = driver.Id,
                    FactoryId = factory.Id,
                    MheTypeId = mheType.Id,
                    CertificationCode = $"CERT-{v.EquipNumber}",
                    ValidFrom = utcNow.AddDays(-1),
                    IsActive = true
                });
                linkDirty = true;
            }
            else if (!qual.IsActive)
            {
                qual.IsActive = true;
                linkDirty = true;
            }

            var initLat = asset.LastLatitude ?? factory.CenterLatitude;
            var initLon = asset.LastLongitude ?? factory.CenterLongitude;

            if (!existingAvails.TryGetValue(driver.Id, out var avail))
            {
                db.DriverAvailabilities.Add(new DriverAvailability
                {
                    DriverId = driver.Id,
                    FactoryId = factory.Id,
                    Status = DriverAvailabilityStatus.Offline,
                    IsOnline = false,
                    CurrentMheAssetId = asset.Id,
                    CurrentLatitude = initLat,
                    CurrentLongitude = initLon,
                    LastLocationAt = utcNow,
                    UpdatedAt = utcNow
                });
                linkDirty = true;
            }
            else if (!avail.CurrentLatitude.HasValue || !avail.CurrentLongitude.HasValue
                || IsOutsidePlantCampus(avail.CurrentLatitude.Value, avail.CurrentLongitude.Value))
            {
                avail.CurrentLatitude = initLat;
                avail.CurrentLongitude = initLon;
                avail.UpdatedAt = utcNow;
                linkDirty = true;
            }
        }

        if (linkDirty)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
