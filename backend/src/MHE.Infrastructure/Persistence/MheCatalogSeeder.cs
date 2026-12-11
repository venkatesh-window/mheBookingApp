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

    private static readonly (string Suffix, string Name, LocationType Type, double LatOffset, double LonOffset)[] PlaceSpecs =
    [
        ("01", "Pt ware house", LocationType.Warehouse, 0.0002, 0.0002),
        ("02", "Pt yard", LocationType.Staging, 0.0005, 0.0002),
        ("03", "Pt supermarket", LocationType.Staging, 0.0008, 0.0002),
        ("04", "Bay 6", LocationType.Bay, 0.0002, 0.0006),
        ("05", "Bay 7", LocationType.Bay, 0.0005, 0.0006),
        ("06", "Bay 8", LocationType.Bay, 0.0008, 0.0006),
        ("07", "Bay 9", LocationType.Bay, 0.0011, 0.0006),
        ("08", "Bay 10", LocationType.Bay, 0.0014, 0.0006),
        ("09", "Pain shop", LocationType.AssemblyLine, 0.0011, 0.0002),
        ("10", "Bay everything", LocationType.Bay, 0.0014, 0.0002),
        ("11", "Lsc 1 warehouse", LocationType.Warehouse, -0.0003, 0.0004),
        ("12", "Lsc 2 warehouse", LocationType.Warehouse, -0.0006, 0.0004),
        ("13", "Lsc 3 warehouse", LocationType.Warehouse, -0.0009, 0.0004),
        ("14", "Sfo dock", LocationType.Dock, -0.0003, -0.0004),
        ("15", "Lsc 2 dock", LocationType.Dock, -0.0006, -0.0004),
        ("16", "Lsc 1 dock", LocationType.Dock, -0.0009, -0.0004),
        ("17", "Lsc 3 dock", LocationType.Dock, -0.0012, -0.0004),
        ("18", "Lsc 4 warehouse", LocationType.Warehouse, -0.0012, 0.0004),
        ("19", "Body yard", LocationType.Staging, 0.0004, -0.0005),
        ("20", "Engine yard", LocationType.Staging, 0.0008, -0.0005),
        ("21", "Old shipment area", LocationType.Dock, 0.0012, -0.0005),
        ("22", "New shipment area", LocationType.Dock, 0.0016, -0.0005),
        ("23", "Tyre yard", LocationType.Staging, 0.0004, -0.0010),
        ("24", "Oht vse", LocationType.AssemblyLine, 0.0008, -0.0010),
        ("25", "ILC H2k - 1", LocationType.Warehouse, -0.0004, -0.0010),
        ("26", "ILC H2k - 2", LocationType.Warehouse, -0.0008, -0.0010)
    ];

    private const double CampusCenterLat = 40.6936;
    private const double CampusCenterLon = -89.5890;

    private static bool IsLegacySeedCenter(double lat, double lon) =>
        Math.Abs(lon - CampusCenterLon) < 0.0001
        && (Math.Abs(lat - 40.7136) < 0.0001 || Math.Abs(lat - 40.7336) < 0.0001 || Math.Abs(lat - 40.7536) < 0.0001);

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
                if (IsLegacySeedCenter(factory.CenterLatitude, factory.CenterLongitude))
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
        var lat = factory.CenterLatitude;
        var lon = factory.CenterLongitude;

        var legacyLocCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            $"F{factory.Code}-STAGE",
            $"F{factory.Code}-DOCK-A",
            $"F{factory.Code}-LINE-B",
            $"F{factory.Code}-SHIP-C"
        };

        var existingLocations = await db.FactoryLocations
            .IgnoreQueryFilters()
            .Where(l => l.FactoryId == factory.Id)
            .ToListAsync(ct);

        var locDirty = false;
        foreach (var loc in existingLocations)
        {
            if (legacyLocCodes.Contains(loc.Code) && loc.IsActive)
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
                if (Math.Abs(existingLoc.Longitude - (CampusCenterLon + ps.LonOffset)) < 0.0001
                    && IsLegacySeedCenter(existingLoc.Latitude - ps.LatOffset, CampusCenterLon))
                {
                    existingLoc.Latitude = CampusCenterLat + ps.LatOffset;
                    existingLoc.Longitude = CampusCenterLon + ps.LonOffset;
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
                Latitude = lat + ps.LatOffset,
                Longitude = lon + ps.LonOffset,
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

        var nodeDirty = false;
        var placeNodes = new List<FactoryRoadNode>(PlaceSpecs.Length);
        foreach (var ps in PlaceSpecs)
        {
            var nodeCode = $"F{factory.Code}-RN-{ps.Suffix}";
            if (!existingNodes.TryGetValue(nodeCode, out var node))
            {
                node = new FactoryRoadNode
                {
                    FactoryId = factory.Id,
                    NodeCode = nodeCode,
                    Name = ps.Name,
                    NodeType = RoadNodeType.StationEntry,
                    Latitude = lat + ps.LatOffset,
                    Longitude = lon + ps.LonOffset,
                    IsRestrictedZone = false,
                    IsActive = true
                };
                db.FactoryRoadNodes.Add(node);
                existingNodes[nodeCode] = node;
                nodeDirty = true;
            }
            else if (Math.Abs(node.Longitude - (CampusCenterLon + ps.LonOffset)) < 0.0001
                && IsLegacySeedCenter(node.Latitude - ps.LatOffset, CampusCenterLon))
            {
                node.Latitude = CampusCenterLat + ps.LatOffset;
                node.Longitude = CampusCenterLon + ps.LonOffset;
                nodeDirty = true;
            }
            placeNodes.Add(node);
        }
        if (nodeDirty)
        {
            await db.SaveChangesAsync(ct);
        }

        var existingEdges = (await db.FactoryRoadEdges
            .IgnoreQueryFilters()
            .Where(e => e.FactoryId == factory.Id)
            .Select(e => e.EdgeCode)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var edgeDirty = false;
        void TryAddEdge(string suffix, FactoryRoadNode a, FactoryRoadNode b)
        {
            var edgeCode = $"F{factory.Code}-RE-{suffix}";
            if (!existingEdges.Add(edgeCode)) return;

            var dist = Math.Max(10.0, GeoMath.HaversineMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude));
            db.FactoryRoadEdges.Add(new FactoryRoadEdge
            {
                FactoryId = factory.Id,
                StartNodeId = a.Id,
                EndNodeId = b.Id,
                EdgeCode = edgeCode,
                DistanceMeters = dist,
                RoadType = RoadType.MainAisle,
                IsOneWay = false,
                RoadStatus = RoadStatus.Open,
                IsRestrictedZone = false,
                SpeedLimitMps = 4.0
            });
            edgeDirty = true;
        }

        // Connect all 26 places in a bidirectional loop + hub shortcuts for valid A* routes everywhere
        for (var i = 0; i < placeNodes.Count; i++)
        {
            var next = (i + 1) % placeNodes.Count;
            TryAddEdge($"LOOP-{i + 1}", placeNodes[i], placeNodes[next]);

            if (i >= 2)
            {
                TryAddEdge($"HUB-{i + 1}", placeNodes[0], placeNodes[i]);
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
            "WH" => "Pt ware house",
            "BAY 6" => "Bay 6",
            "BAY 7" => "Bay 7",
            "BAY 8" => "Bay 8",
            "BAY 9" => "Bay 9",
            "BAY 10" => "Bay 10",
            "PAINT PLANT" or "PAINTSHOP" => "Pain shop",
            "LSC-1" or "LSC1" or "LSC - 1" => "Lsc 1 warehouse",
            "LSC-2" => "Lsc 2 warehouse",
            "OHT" or "OHT LOGISTICS" => "Oht vse",
            "ENGINE YARD" => "Engine yard",
            "SHIPMENT" or "EXT WH" => "New shipment area",
            _ => null
        };
        return targetName is null
            ? locations.FirstOrDefault(l => string.Equals(l.Name, "Pt ware house", StringComparison.OrdinalIgnoreCase))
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
                    || IsLegacySeedCenter(asset.LastLatitude.Value, asset.LastLongitude.Value))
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
            else if (avail.CurrentLatitude.HasValue && avail.CurrentLongitude.HasValue
                && IsLegacySeedCenter(avail.CurrentLatitude.Value, avail.CurrentLongitude.Value))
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
