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

    private sealed record SeedFactorySpec(
        string Code,
        string Name,
        double CenterLat,
        double CenterLon,
        IReadOnlyDictionary<string, string[]> AssetsByTypeCode);

    private static readonly SeedTypeSpec[] MheTypeSpecs =
    [
        new("FORKLIFT", "Forklift", "Counterbalance industrial forklift for heavy pallet and crate handling.", 1000m, 5000m, 3.5, "forklift"),
        new("TUGGER", "Tugger", "Industrial tugger tractor for train and cart material movement.", 500m, 3500m, 3.2, "forklift"),
        new("TOW_TRUCK", "Tow-truck", "Heavy yard tow truck for trailer and bulk carrier haulage.", 1500m, 6000m, 3.0, "forklift"),
        new("STACKER", "Stacker", "Electric stacker for aisle lifting and staging operations.", 500m, 2500m, 2.4, "pallet-truck"),
        new("HIGH_REACH", "High reach", "High-reach truck for elevated warehouse racking and retrieval.", 500m, 2500m, 3.0, "reach-truck"),
        new("OTHERS", "Others", "Specialized auxiliary material handling equipment.", 500m, 5000m, 2.5, "forklift")
    ];

    private static readonly HashSet<string> LegacyDeprecatedTypeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ORDER_PICKER",
        "PALLET_JACK",
        "SIDE_LOADER",
        "WALKIE_STACKER"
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

    private static readonly SeedFactorySpec[] FactorySpecs =
    [
        new(
            "1",
            "Factory 1",
            CampusCenterLat,
            CampusCenterLon,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12345", "12346"],
                ["HIGH_REACH"] = ["12347", "12348"],
                ["TUGGER"] = ["12349", "12350"],
                ["TOW_TRUCK"] = ["12351", "12352"],
                ["STACKER"] = ["12353", "12354"],
                ["OTHERS"] = ["12385"]
            }),
        new(
            "2",
            "Factory 2",
            CampusCenterLat,
            CampusCenterLon,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12355", "12356"],
                ["HIGH_REACH"] = ["12357", "12358"],
                ["TUGGER"] = ["12359", "12360"],
                ["TOW_TRUCK"] = ["12361", "12362"],
                ["STACKER"] = ["12363", "12364"],
                ["OTHERS"] = ["12386"]
            }),
        new(
            "3",
            "Factory 3",
            CampusCenterLat,
            CampusCenterLon,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12365", "12366"],
                ["HIGH_REACH"] = ["12367", "12368"],
                ["TUGGER"] = ["12369", "12370"],
                ["TOW_TRUCK"] = ["12371", "12372"],
                ["STACKER"] = ["12373", "12374"],
                ["OTHERS"] = ["12387"]
            }),
        new(
            "4",
            "Factory 4",
            CampusCenterLat,
            CampusCenterLon,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12375", "12376"],
                ["HIGH_REACH"] = ["12377", "12378"],
                ["TUGGER"] = ["12379", "12380"],
                ["TOW_TRUCK"] = ["12381", "12382"],
                ["STACKER"] = ["12383", "12384"],
                ["OTHERS"] = ["12388"]
            })
    ];

    private static bool IsLegacySeedCenter(double lat, double lon) =>
        Math.Abs(lon - CampusCenterLon) < 0.0001
        && (Math.Abs(lat - 40.7136) < 0.0001 || Math.Abs(lat - 40.7336) < 0.0001 || Math.Abs(lat - 40.7536) < 0.0001);

    public static async Task SeedAsync(MheDbContext db, CancellationToken ct = default)
    {
        var utcNow = DateTimeOffset.UtcNow;

        foreach (var spec in FactorySpecs)
        {
            var factory = await db.Factories
                .IgnoreQueryFilters()
                .Include(f => f.DispatchConfig)
                .FirstOrDefaultAsync(f => f.Code == spec.Code, ct);

            if (factory is null)
            {
                factory = new Factory
                {
                    Code = spec.Code,
                    Name = spec.Name,
                    Timezone = "UTC",
                    CenterLatitude = spec.CenterLat,
                    CenterLongitude = spec.CenterLon,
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
                if (!string.Equals(factory.Name, spec.Name, StringComparison.Ordinal))
                {
                    factory.Name = spec.Name;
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
                    PickupGeofenceRadiusMeters = 50.0,
                    DeliveryGeofenceRadiusMeters = 50.0,
                    ArrivalMaxGpsAccuracyMeters = 100.0,
                    ArrivalMaxGpsAgeSeconds = 120.0,
                    UpdatedAt = utcNow
                });
                await db.SaveChangesAsync(ct);
            }
            else if (factory.DispatchConfig.DriverHeartbeatTtlSeconds < 86400)
            {
                factory.DispatchConfig.DriverHeartbeatTtlSeconds = 86400;
                factory.DispatchConfig.UpdatedAt = utcNow;
                await db.SaveChangesAsync(ct);
            }

            await EnsureLocationsAndRoadGraphAsync(db, factory, ct);

            var typeMap = await EnsureMheTypesAsync(db, factory.Id, ct);
            var existingAssetNumbers = (await db.MheAssets
                .IgnoreQueryFilters()
                .Where(a => a.FactoryId == factory.Id)
                .ToListAsync(ct))
                .ToDictionary(a => a.AssetNumber, StringComparer.OrdinalIgnoreCase);

            foreach (var (typeCode, assetNumbers) in spec.AssetsByTypeCode)
            {
                var mheType = typeMap[typeCode];
                foreach (var assetNum in assetNumbers)
                {
                    if (!existingAssetNumbers.TryGetValue(assetNum, out var asset))
                    {
                        asset = new MheAsset
                        {
                            FactoryId = factory.Id,
                            MheTypeId = mheType.Id,
                            AssetNumber = assetNum,
                            CapacityKg = mheType.MaxCapacityKg,
                            OperationalStatus = MheOperationalStatus.Operational,
                            AvailabilityStatus = MheAvailabilityStatus.Available,
                            LastLatitude = factory.CenterLatitude,
                            LastLongitude = factory.CenterLongitude,
                            UpdatedAt = utcNow
                        };
                        db.MheAssets.Add(asset);
                        await db.SaveChangesAsync(ct);
                        existingAssetNumbers[assetNum] = asset;
                    }
                    else
                    {
                        var assetDirty = false;
                        if (asset.MheTypeId != mheType.Id)
                        {
                            asset.MheTypeId = mheType.Id;
                            assetDirty = true;
                        }
                        if (asset.LastLatitude.HasValue && asset.LastLongitude.HasValue
                            && IsLegacySeedCenter(asset.LastLatitude.Value, asset.LastLongitude.Value))
                        {
                            asset.LastLatitude = factory.CenterLatitude;
                            asset.LastLongitude = factory.CenterLongitude;
                            assetDirty = true;
                        }
                        if (assetDirty)
                        {
                            asset.UpdatedAt = utcNow;
                            await db.SaveChangesAsync(ct);
                        }
                    }

                    await EnsureOperatorSlotForAssetAsync(db, factory, mheType, asset, utcNow, ct);
                }
            }
        }
    }

    private static async Task<Dictionary<string, MheType>> EnsureMheTypesAsync(
        MheDbContext db,
        Guid factoryId,
        CancellationToken ct)
    {
        var existing = (await db.MheTypes
            .IgnoreQueryFilters()
            .Where(t => t.FactoryId == factoryId)
            .ToListAsync(ct))
            .ToDictionary(t => t.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var ts in MheTypeSpecs)
        {
            if (existing.TryGetValue(ts.Code, out var found))
            {
                if (!found.IsActive || found.Name != ts.Name || found.IconKey != ts.IconKey)
                {
                    found.IsActive = true;
                    found.Name = ts.Name;
                    found.Description = ts.Description;
                    found.IconKey = ts.IconKey;
                    await db.SaveChangesAsync(ct);
                }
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
            await db.SaveChangesAsync(ct);
            existing[ts.Code] = entity;
        }

        foreach (var legacyCode in LegacyDeprecatedTypeCodes)
        {
            if (existing.TryGetValue(legacyCode, out var legacy) && legacy.IsActive)
            {
                legacy.IsActive = false;
                await db.SaveChangesAsync(ct);
            }
        }

        return existing;
    }

    private static async Task EnsureLocationsAndRoadGraphAsync(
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

        foreach (var loc in existingLocations)
        {
            if (legacyLocCodes.Contains(loc.Code) && loc.IsActive)
            {
                loc.IsActive = false;
                loc.IsPickupAllowed = false;
                loc.IsDropAllowed = false;
            }
        }

        var existingLocMap = existingLocations.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);

        foreach (var ps in PlaceSpecs)
        {
            var code = $"F{factory.Code}-{ps.Suffix}";
            if (existingLocMap.TryGetValue(code, out var existingLoc))
            {
                // Migrate legacy per-factory shifted placeholder coords (40.7136/40.7336/40.7536 + offset) to shared campus coords
                if (Math.Abs(existingLoc.Longitude - (CampusCenterLon + ps.LonOffset)) < 0.0001
                    && IsLegacySeedCenter(existingLoc.Latitude - ps.LatOffset, CampusCenterLon))
                {
                    existingLoc.Latitude = CampusCenterLat + ps.LatOffset;
                    existingLoc.Longitude = CampusCenterLon + ps.LonOffset;
                }
                continue;
            }

            db.FactoryLocations.Add(new FactoryLocation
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
            });
        }
        await db.SaveChangesAsync(ct);

        var existingNodes = (await db.FactoryRoadNodes
            .IgnoreQueryFilters()
            .Where(n => n.FactoryId == factory.Id)
            .ToListAsync(ct))
            .ToDictionary(n => n.NodeCode, StringComparer.OrdinalIgnoreCase);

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
                await db.SaveChangesAsync(ct);
                existingNodes[nodeCode] = node;
            }
            else if (Math.Abs(node.Longitude - (CampusCenterLon + ps.LonOffset)) < 0.0001
                && IsLegacySeedCenter(node.Latitude - ps.LatOffset, CampusCenterLon))
            {
                node.Latitude = CampusCenterLat + ps.LatOffset;
                node.Longitude = CampusCenterLon + ps.LonOffset;
                await db.SaveChangesAsync(ct);
            }
            placeNodes.Add(node);
        }

        var existingEdges = (await db.FactoryRoadEdges
            .IgnoreQueryFilters()
            .Where(e => e.FactoryId == factory.Id)
            .Select(e => e.EdgeCode)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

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
        await db.SaveChangesAsync(ct);
    }

    private static async Task EnsureOperatorSlotForAssetAsync(
        MheDbContext db,
        Factory factory,
        MheType mheType,
        MheAsset asset,
        DateTimeOffset utcNow,
        CancellationToken ct)
    {
        var driverCode = $"OP-{asset.AssetNumber}";
        var driver = await db.Drivers
            .FirstOrDefaultAsync(d => d.DriverCode == driverCode, ct);

        if (driver is null)
        {
            driver = new Driver
            {
                DriverCode = driverCode,
                DisplayName = $"Operator {asset.AssetNumber}",
                BadgeNumber = asset.AssetNumber,
                IsActive = true,
                CreatedAt = utcNow
            };
            db.Drivers.Add(driver);
            await db.SaveChangesAsync(ct);
        }

        var hasAssignment = await db.DriverFactoryAssignments
            .IgnoreQueryFilters()
            .AnyAsync(a => a.FactoryId == factory.Id && a.DriverId == driver.Id, ct);

        if (!hasAssignment)
        {
            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                IsPrimary = true,
                IsActive = true,
                AssignedAt = utcNow
            });
        }

        var hasQual = await db.DriverQualifications
            .IgnoreQueryFilters()
            .AnyAsync(q => q.FactoryId == factory.Id && q.DriverId == driver.Id && q.MheTypeId == mheType.Id, ct);

        if (!hasQual)
        {
            db.DriverQualifications.Add(new DriverQualification
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                MheTypeId = mheType.Id,
                CertificationCode = $"CERT-{asset.AssetNumber}",
                ValidFrom = utcNow.AddDays(-1),
                IsActive = true
            });
        }

        var existingAvail = await db.DriverAvailabilities
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.FactoryId == factory.Id && a.DriverId == driver.Id, ct);

        if (existingAvail is null)
        {
            db.DriverAvailabilities.Add(new DriverAvailability
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                Status = DriverAvailabilityStatus.Offline,
                IsOnline = false,
                CurrentMheAssetId = asset.Id,
                CurrentLatitude = factory.CenterLatitude,
                CurrentLongitude = factory.CenterLongitude,
                LastLocationAt = utcNow,
                UpdatedAt = utcNow
            });
        }
        else if (existingAvail.CurrentLatitude.HasValue && existingAvail.CurrentLongitude.HasValue
            && IsLegacySeedCenter(existingAvail.CurrentLatitude.Value, existingAvail.CurrentLongitude.Value))
        {
            existingAvail.CurrentLatitude = factory.CenterLatitude;
            existingAvail.CurrentLongitude = factory.CenterLongitude;
            existingAvail.UpdatedAt = utcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}
