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
        new("ORDER_PICKER", "Order Picker", "High-reach order picker for elevated racking and bin picking.", 500m, 2000m, 3.0, "reach-truck"),
        new("PALLET_JACK", "Pallet Jack", "Powered pallet jack for rapid dock-to-staging horizontal transport.", 500m, 2500m, 2.5, "pallet-truck"),
        new("SIDE_LOADER", "Side Loader", "Narrow-aisle side loader for long bar, sheet, and bulk material loads.", 1500m, 6000m, 3.2, "forklift"),
        new("WALKIE_STACKER", "Walkie Stacker", "Compact electric walkie stacker for tight aisle stacking and bay staging.", 500m, 2000m, 2.2, "pallet-truck")
    ];

    private static readonly SeedFactorySpec[] FactorySpecs =
    [
        new(
            "1",
            "Factory 1",
            40.6936,
            -89.5890,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12345", "12346"],
                ["ORDER_PICKER"] = ["12347", "12348"],
                ["PALLET_JACK"] = ["12349", "12350"],
                ["SIDE_LOADER"] = ["12351", "12352"],
                ["WALKIE_STACKER"] = ["12353", "12354"]
            }),
        new(
            "2",
            "Factory 2",
            40.7136,
            -89.5890,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12355", "12356"],
                ["ORDER_PICKER"] = ["12357", "12358"],
                ["PALLET_JACK"] = ["12359", "12360"],
                ["SIDE_LOADER"] = ["12361", "12362"],
                ["WALKIE_STACKER"] = ["12363", "12364"]
            }),
        new(
            "3",
            "Factory 3",
            40.7336,
            -89.5890,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12365", "12366"],
                ["ORDER_PICKER"] = ["12367", "12368"],
                ["PALLET_JACK"] = ["12369", "12370"],
                ["SIDE_LOADER"] = ["12371", "12372"],
                ["WALKIE_STACKER"] = ["12373", "12374"]
            }),
        new(
            "4",
            "Factory 4",
            40.7536,
            -89.5890,
            new Dictionary<string, string[]>
            {
                ["FORKLIFT"] = ["12375", "12376"],
                ["ORDER_PICKER"] = ["12377", "12378"],
                ["PALLET_JACK"] = ["12379", "12380"],
                ["SIDE_LOADER"] = ["12381", "12382"],
                ["WALKIE_STACKER"] = ["12383", "12384"]
            })
    ];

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
                    GeofenceRadiusMeters = 2500,
                    IsActive = true,
                    IsPilot = false,
                    CreatedAt = utcNow
                };
                db.Factories.Add(factory);
                await db.SaveChangesAsync(ct);
            }
            else if (!string.Equals(factory.Name, spec.Name, StringComparison.Ordinal))
            {
                factory.Name = spec.Name;
                await db.SaveChangesAsync(ct);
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
                    DriverHeartbeatTtlSeconds = 600,
                    PickupGeofenceRadiusMeters = 50.0,
                    DeliveryGeofenceRadiusMeters = 50.0,
                    ArrivalMaxGpsAccuracyMeters = 100.0,
                    ArrivalMaxGpsAgeSeconds = 120.0,
                    UpdatedAt = utcNow
                });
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
                    else if (asset.MheTypeId != mheType.Id)
                    {
                        asset.MheTypeId = mheType.Id;
                        asset.UpdatedAt = utcNow;
                        await db.SaveChangesAsync(ct);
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
            if (existing.ContainsKey(ts.Code)) continue;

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

        return existing;
    }

    private static async Task EnsureLocationsAndRoadGraphAsync(
        MheDbContext db,
        Factory factory,
        CancellationToken ct)
    {
        var lat = factory.CenterLatitude;
        var lon = factory.CenterLongitude;

        var locDefs = new[]
        {
            (Code: $"F{factory.Code}-STAGE", Name: $"{factory.Name} — Central Staging", Type: LocationType.Staging, Zone: "Staging", Lat: lat, Lon: lon),
            (Code: $"F{factory.Code}-DOCK-A", Name: $"{factory.Name} — Receiving Dock A", Type: LocationType.Dock, Zone: "North Dock", Lat: lat + 0.0006, Lon: lon + 0.0005),
            (Code: $"F{factory.Code}-LINE-B", Name: $"{factory.Name} — Assembly Line B", Type: LocationType.AssemblyLine, Zone: "Assembly", Lat: lat - 0.0010, Lon: lon + 0.0009),
            (Code: $"F{factory.Code}-SHIP-C", Name: $"{factory.Name} — Shipping Bay C", Type: LocationType.Bay, Zone: "Shipping", Lat: lat + 0.0014, Lon: lon - 0.0012)
        };

        var existingCodes = (await db.FactoryLocations
            .IgnoreQueryFilters()
            .Where(l => l.FactoryId == factory.Id)
            .Select(l => l.Code)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var ld in locDefs)
        {
            if (existingCodes.Contains(ld.Code)) continue;
            db.FactoryLocations.Add(new FactoryLocation
            {
                FactoryId = factory.Id,
                Code = ld.Code,
                Name = ld.Name,
                LocationType = ld.Type,
                ZoneName = ld.Zone,
                Latitude = ld.Lat,
                Longitude = ld.Lon,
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

        for (var i = 0; i < locDefs.Length; i++)
        {
            var ld = locDefs[i];
            var nodeCode = $"F{factory.Code}-N{i + 1}";
            if (existingNodes.ContainsKey(nodeCode)) continue;

            var node = new FactoryRoadNode
            {
                FactoryId = factory.Id,
                NodeCode = nodeCode,
                Name = ld.Name,
                NodeType = RoadNodeType.StationEntry,
                Latitude = ld.Lat,
                Longitude = ld.Lon,
                IsRestrictedZone = false,
                IsActive = true
            };
            db.FactoryRoadNodes.Add(node);
            await db.SaveChangesAsync(ct);
            existingNodes[nodeCode] = node;
        }

        var existingEdges = (await db.FactoryRoadEdges
            .IgnoreQueryFilters()
            .Where(e => e.FactoryId == factory.Id)
            .Select(e => e.EdgeCode)
            .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var pairs = new[]
        {
            ("E1", $"F{factory.Code}-N1", $"F{factory.Code}-N2"),
            ("E2", $"F{factory.Code}-N1", $"F{factory.Code}-N3"),
            ("E3", $"F{factory.Code}-N1", $"F{factory.Code}-N4"),
            ("E4", $"F{factory.Code}-N2", $"F{factory.Code}-N3"),
            ("E5", $"F{factory.Code}-N3", $"F{factory.Code}-N4"),
            ("E6", $"F{factory.Code}-N2", $"F{factory.Code}-N4")
        };

        foreach (var (suffix, fromCode, toCode) in pairs)
        {
            var edgeCode = $"F{factory.Code}-{suffix}";
            if (existingEdges.Contains(edgeCode)) continue;

            var a = existingNodes[fromCode];
            var b = existingNodes[toCode];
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

        var hasAvail = await db.DriverAvailabilities
            .IgnoreQueryFilters()
            .AnyAsync(a => a.FactoryId == factory.Id && a.DriverId == driver.Id, ct);

        if (!hasAvail)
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

        await db.SaveChangesAsync(ct);
    }
}
