using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MHE.Application.Common;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Imports;
using MHE.Application.Modules.Mhe;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class FactoryRepository : IFactoryRepository
{
    private readonly MheDbContext _db;

    public FactoryRepository(MheDbContext db) => _db = db;

    public Task<Factory?> GetFactoryWithConfigAsync(Guid factoryId, CancellationToken ct = default) =>
        _db.Factories
            .Include(f => f.DispatchConfig)
            .FirstOrDefaultAsync(f => f.Id == factoryId && f.IsActive, ct);

    public Task<Factory?> GetFactoryByCodeAsync(string code, CancellationToken ct = default) =>
        _db.Factories
            .Include(f => f.DispatchConfig)
            .FirstOrDefaultAsync(f => f.Code == code.ToUpperInvariant(), ct);

    public async Task<IReadOnlyList<FactoryLocation>> GetLocationsAsync(
        Guid factoryId,
        string? search,
        BookingLocationRole? role,
        CancellationToken ct = default)
    {
        var query = _db.FactoryLocations
            .AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.IsActive);

        if (role == BookingLocationRole.Pickup)
            query = query.Where(l => l.IsPickupAllowed);
        else if (role == BookingLocationRole.Drop)
            query = query.Where(l => l.IsDropAllowed);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            query = query.Where(l => EF.Functions.ILike(l.Name, term) || EF.Functions.ILike(l.Code, term) || EF.Functions.ILike(l.ZoneName, term));
        }

        return await query.OrderBy(l => l.Code).ThenBy(l => l.Name).ToListAsync(ct);
    }

    public Task<FactoryLocation?> GetLocationByIdAsync(Guid factoryId, Guid locationId, CancellationToken ct = default) =>
        _db.FactoryLocations.FirstOrDefaultAsync(l => l.FactoryId == factoryId && l.Id == locationId && l.IsActive, ct);

    public async Task UpdateDispatchConfigAsync(FactoryDispatchConfig config, CancellationToken ct = default)
    {
        _db.FactoryDispatchConfigs.Update(config);
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class ProvisioningRepository : IProvisioningRepository
{
    private readonly MheDbContext _db;

    public ProvisioningRepository(MheDbContext db) => _db = db;

    public Task<ProvisionedContext?> GetActiveContextByTokenHashAsync(string tokenHash, CancellationToken ct = default) =>
        _db.ProvisionedContexts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TokenHash == tokenHash && !p.IsRevoked, ct);

    public Task<ProvisionedContext?> GetContextByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.ProvisionedContexts.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == id, ct);

    public async Task AddContextAsync(ProvisionedContext context, CancellationToken ct = default)
    {
        _db.ProvisionedContexts.Add(context);
        await _db.SaveChangesAsync(ct);
    }

    public async Task RevokeContextAsync(Guid factoryId, Guid provisionedContextId, CancellationToken ct = default)
    {
        var item = await _db.ProvisionedContexts
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.FactoryId == factoryId && p.Id == provisionedContextId, ct);

        if (item is not null)
        {
            item.IsRevoked = true;
            await _db.SaveChangesAsync(ct);
        }
    }
}

public sealed class MheRepository : IMheRepository
{
    private readonly MheDbContext _db;

    public MheRepository(MheDbContext db) => _db = db;

    public async Task<IReadOnlyList<(MheType Type, int TotalOperational, int CurrentlyAvailable)>> GetFactoryCatalogAsync(
        Guid factoryId,
        CancellationToken ct = default)
    {
        var types = await _db.MheTypes
            .AsNoTracking()
            .Where(t => t.FactoryId == factoryId && t.IsActive)
            .OrderBy(t =>
                t.Code == "FORKLIFT" ? 0 :
                t.Code == "TUGGER" ? 1 :
                t.Code == "TOW_TRUCK" ? 2 :
                t.Code == "STACKER" ? 3 :
                t.Code == "HIGH_REACH" ? 4 :
                t.Code == "OTHERS" ? 5 : 99)
            .ThenBy(t => t.Name)
            .ToListAsync(ct);

        var counts = await _db.MheAssets
            .AsNoTracking()
            .Where(a => a.FactoryId == factoryId && a.OperationalStatus == MheOperationalStatus.Operational)
            .GroupBy(a => a.MheTypeId)
            .Select(g => new
            {
                MheTypeId = g.Key,
                Total = g.Count(),
                Available = g.Count(a => a.AvailabilityStatus == MheAvailabilityStatus.Available && a.CurrentBookingId == null)
            })
            .ToDictionaryAsync(x => x.MheTypeId, ct);

        return types
            .Select(t => counts.TryGetValue(t.Id, out var c)
                ? (t, c.Total, c.Available)
                : (t, 0, 0))
            .ToList();
    }

    public Task<MheType?> GetMheTypeAsync(Guid factoryId, Guid mheTypeId, CancellationToken ct = default) =>
        _db.MheTypes.FirstOrDefaultAsync(t => t.FactoryId == factoryId && t.Id == mheTypeId && t.IsActive, ct);

    public async Task<MHE.Application.DTOs.ScheduledAvailabilityResponseDto> SearchScheduledAvailabilityAsync(
        Guid factoryId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        Guid? mheTypeId,
        decimal? requiredCapacityKg,
        CancellationToken ct = default)
    {
        var assetsQuery = _db.MheAssets
            .AsNoTracking()
            .Include(a => a.MheType)
            .Where(a => a.FactoryId == factoryId
                && a.OperationalStatus == MheOperationalStatus.Operational
                && a.MheType.IsActive);

        if (mheTypeId.HasValue)
            assetsQuery = assetsQuery.Where(a => a.MheTypeId == mheTypeId.Value);

        if (requiredCapacityKg.HasValue)
            assetsQuery = assetsQuery.Where(a => a.CapacityKg >= requiredCapacityKg.Value);

        var matchingAssets = await assetsQuery.ToListAsync(ct);

        var activeBookingsQuery = _db.Bookings
            .AsNoTracking()
            .Where(b => b.FactoryId == factoryId
                && b.Status != BookingStatus.Completed
                && b.Status != BookingStatus.Cancelled
                && b.Status != BookingStatus.Expired
                && b.Status != BookingStatus.Failed
                && b.Status != BookingStatus.DriverNotFound);

        if (mheTypeId.HasValue)
            activeBookingsQuery = activeBookingsQuery.Where(b => b.MheTypeId == mheTypeId.Value);

        var overlappingBookings = (await activeBookingsQuery
            .Select(b => new
            {
                b.MheTypeId,
                b.AllocatedMheAssetId,
                Start = b.ScheduledStartAt ?? b.CreatedAt,
                b.EstimatedDurationMinutes
            })
            .ToListAsync(ct))
            .Where(x =>
            {
                var existingEnd = x.Start.AddMinutes(x.EstimatedDurationMinutes);
                return x.Start < windowEndUtc && existingEnd > windowStartUtc;
            })
            .ToList();

        var bookedAssetIds = overlappingBookings
            .Where(x => x.AllocatedMheAssetId.HasValue)
            .Select(x => x.AllocatedMheAssetId!.Value)
            .ToHashSet();

        var unassignedOverlapsByType = overlappingBookings
            .Where(x => !x.AllocatedMheAssetId.HasValue)
            .GroupBy(x => x.MheTypeId)
            .ToDictionary(g => g.Key, g => g.Count());

        var totalOverlapsByType = overlappingBookings
            .GroupBy(x => x.MheTypeId)
            .ToDictionary(g => g.Key, g => g.Count());

        var qualifiedDriverQuery = _db.DriverQualifications
            .AsNoTracking()
            .Join(_db.DriverFactoryAssignments.AsNoTracking(),
                q => new { q.DriverId, q.FactoryId },
                a => new { a.DriverId, a.FactoryId },
                (q, a) => new { q, a })
            .Where(x => x.q.FactoryId == factoryId
                && x.q.IsActive
                && x.q.ValidFrom <= windowStartUtc
                && (x.q.ValidUntil == null || x.q.ValidUntil >= windowStartUtc)
                && x.a.IsActive);

        if (mheTypeId.HasValue)
            qualifiedDriverQuery = qualifiedDriverQuery.Where(x => x.q.MheTypeId == mheTypeId.Value);

        var qualifiedDriversByType = (await qualifiedDriverQuery
            .Select(x => new { x.q.MheTypeId, x.q.DriverId })
            .Distinct()
            .ToListAsync(ct))
            .GroupBy(x => x.MheTypeId)
            .ToDictionary(g => g.Key, g => g.Count());

        var conflictFreeAssets = matchingAssets
            .Where(a => !bookedAssetIds.Contains(a.Id))
            .OrderBy(a => int.TryParse(a.AssetNumber, out var num) ? num : int.MaxValue)
            .ThenBy(a => a.AssetNumber, StringComparer.OrdinalIgnoreCase)
            .Select(a => new MHE.Application.DTOs.ScheduledAvailableVehicleDto(
                a.Id,
                a.AssetNumber,
                a.MheTypeId,
                a.MheType.Code,
                a.MheType.Name,
                a.CapacityKg))
            .ToList();

        var allocatedOverlapCount = matchingAssets.Count(a => bookedAssetIds.Contains(a.Id));
        var unassignedOverlapCount = overlappingBookings.Count(x => !x.AllocatedMheAssetId.HasValue);
        var netAvailableSlots = 0;

        foreach (var grp in matchingAssets.GroupBy(a => a.MheTypeId))
        {
            var freeAssetsForType = grp.Count(a => !bookedAssetIds.Contains(a.Id));
            var unassignedForType = unassignedOverlapsByType.GetValueOrDefault(grp.Key, 0);
            var totalForType = totalOverlapsByType.GetValueOrDefault(grp.Key, 0);
            var qualifiedForType = qualifiedDriversByType.GetValueOrDefault(grp.Key, 0);

            var assetSlots = Math.Max(0, freeAssetsForType - unassignedForType);
            var driverSlots = Math.Max(0, qualifiedForType - totalForType);
            netAvailableSlots += Math.Min(assetSlots, driverSlots);
        }

        var qualifiedDriversCount = qualifiedDriversByType.Values.Sum();
        var canSchedule = netAvailableSlots > 0;
        var summary = matchingAssets.Count == 0
            ? "No operational vehicles in this factory match your selected equipment category and load."
            : qualifiedDriversCount == 0
                ? "No qualified operators are registered for the selected equipment category at that time."
                : netAvailableSlots == 0
                    ? "All matching vehicles already have bookings during the selected scheduled window."
                    : $"{netAvailableSlots} slot(s) free with no conflicting bookings during the scheduled window ({conflictFreeAssets.Count} conflict-free vehicle(s) found).";

        return new MHE.Application.DTOs.ScheduledAvailabilityResponseDto(
            windowStartUtc,
            windowEndUtc,
            matchingAssets.Count,
            allocatedOverlapCount,
            unassignedOverlapCount,
            netAvailableSlots,
            qualifiedDriversCount,
            canSchedule,
            summary,
            netAvailableSlots > 0 ? conflictFreeAssets : []);
    }
}

public sealed class FactoryRoadGraphRepository : IFactoryRoadGraphRepository
{
    private readonly MheDbContext _db;
    private readonly IMemoryCache _cache;

    public FactoryRoadGraphRepository(MheDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<RoadGraph> GetFactoryGraphAsync(Guid factoryId, CancellationToken ct = default)
    {
        var cacheKey = $"roadgraph:{factoryId}";
        if (_cache.TryGetValue(cacheKey, out RoadGraph? cached) && cached is not null)
            return cached;

        var nodes = await _db.FactoryRoadNodes
            .AsNoTracking()
            .Where(n => n.FactoryId == factoryId && n.IsActive)
            .Select(n => new RoadNodeModel(n.Id, n.FactoryId, n.NodeCode, n.Name, n.NodeType, n.Latitude, n.Longitude, n.IsRestrictedZone, n.IsActive))
            .ToDictionaryAsync(n => n.Id, ct);

        var rawEdges = await _db.FactoryRoadEdges
            .AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .ToListAsync(ct);

        var edges = rawEdges.Select(e => new RoadEdgeModel(
            e.Id,
            e.FactoryId,
            e.StartNodeId,
            e.EndNodeId,
            e.EdgeCode,
            e.DistanceMeters,
            e.RoadType,
            e.IsOneWay,
            e.RoadStatus,
            e.IsRestrictedZone,
            string.IsNullOrWhiteSpace(e.AllowedMheTypeCodesJson)
                ? Array.Empty<string>()
                : JsonSerializer.Deserialize<string[]>(e.AllowedMheTypeCodesJson) ?? Array.Empty<string>(),
            e.MaxWeightKg,
            e.MaxHeightMeters,
            e.MaxWidthMeters,
            e.SpeedLimitMps)).ToList();

        var graph = new RoadGraph(factoryId, nodes, edges);
        _cache.Set(cacheKey, graph, TimeSpan.FromMinutes(10));
        return graph;
    }

    public Task<FactoryRoadEdge?> GetEdgeByIdAsync(Guid factoryId, Guid edgeId, CancellationToken ct = default) =>
        _db.FactoryRoadEdges.FirstOrDefaultAsync(e => e.FactoryId == factoryId && e.Id == edgeId, ct);

    public async Task<bool> UpdateEdgeStatusAsync(Guid factoryId, Guid edgeId, RoadStatus status, CancellationToken ct = default)
    {
        var edge = await _db.FactoryRoadEdges.FirstOrDefaultAsync(e => e.FactoryId == factoryId && e.Id == edgeId, ct);
        if (edge is null) return false;

        edge.RoadStatus = status;
        await _db.SaveChangesAsync(ct);
        InvalidateCache(factoryId);
        return true;
    }

    public void InvalidateCache(Guid factoryId) => _cache.Remove($"roadgraph:{factoryId}");
}

public sealed class ImportPersistenceRepository : IImportPersistenceRepository
{
    private readonly MheDbContext _db;

    public ImportPersistenceRepository(MheDbContext db) => _db = db;

    public async Task<Dictionary<string, Factory>> GetFactoriesByCodeAsync(CancellationToken ct = default) =>
        await _db.Factories.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(f => f.Code, StringComparer.OrdinalIgnoreCase, ct);

    public async Task<Dictionary<string, FactoryLocation>> GetLocationsByCodeAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.FactoryLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId)
            .ToDictionaryAsync(l => l.Code, StringComparer.OrdinalIgnoreCase, ct);

    public async Task<Dictionary<string, FactoryRoadNode>> GetRoadNodesByCodeAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.FactoryRoadNodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.FactoryId == factoryId)
            .ToDictionaryAsync(n => n.NodeCode, StringComparer.OrdinalIgnoreCase, ct);

    public async Task<HashSet<string>> GetRoadEdgeCodesAsync(Guid factoryId, CancellationToken ct = default) =>
        (await _db.FactoryRoadEdges.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .Select(e => e.EdgeCode)
            .ToListAsync(ct))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<Dictionary<string, MheType>> GetMheTypesByCodeAsync(Guid factoryId, CancellationToken ct = default) =>
        await _db.MheTypes.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.FactoryId == factoryId)
            .ToDictionaryAsync(t => t.Code, StringComparer.OrdinalIgnoreCase, ct);

    public async Task<HashSet<string>> GetAllMheAssetNumbersAsync(CancellationToken ct = default) =>
        (await _db.MheAssets.IgnoreQueryFilters().AsNoTracking()
            .Select(a => a.AssetNumber)
            .ToListAsync(ct))
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<Dictionary<string, Driver>> GetDriversByCodeAsync(CancellationToken ct = default) =>
        await _db.Drivers.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(d => d.DriverCode, StringComparer.OrdinalIgnoreCase, ct);

    public async Task<HashSet<(Guid DriverId, Guid FactoryId)>> GetDriverFactoryAssignmentKeysAsync(CancellationToken ct = default) =>
        (await _db.DriverFactoryAssignments.IgnoreQueryFilters().AsNoTracking()
            .Select(a => new { a.DriverId, a.FactoryId })
            .ToListAsync(ct))
        .Select(x => (x.DriverId, x.FactoryId))
        .ToHashSet();

    public async Task<HashSet<(Guid DriverId, Guid FactoryId, Guid MheTypeId)>> GetDriverQualificationKeysAsync(CancellationToken ct = default) =>
        (await _db.DriverQualifications.IgnoreQueryFilters().AsNoTracking()
            .Select(q => new { q.DriverId, q.FactoryId, q.MheTypeId })
            .ToListAsync(ct))
        .Select(x => (x.DriverId, x.FactoryId, x.MheTypeId))
        .ToHashSet();

    public async Task ExecuteImportTransactionAsync(
        DataImportJob job,
        Func<CancellationToken, Task> persistAction,
        CancellationToken ct = default)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        try
        {
            await persistAction(ct);
            _db.DataImportJobs.Add(job);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task SaveImportJobOnlyAsync(DataImportJob job, CancellationToken ct = default)
    {
        _db.DataImportJobs.Add(job);
        await _db.SaveChangesAsync(ct);
    }

    public Task AddFactoriesAsync(IEnumerable<Factory> factories, CancellationToken ct = default)
    {
        _db.Factories.AddRange(factories);
        return Task.CompletedTask;
    }

    public Task AddFactoryLocationsAsync(IEnumerable<FactoryLocation> locations, CancellationToken ct = default)
    {
        _db.FactoryLocations.AddRange(locations);
        return Task.CompletedTask;
    }

    public Task AddRoadNodesAsync(IEnumerable<FactoryRoadNode> nodes, CancellationToken ct = default)
    {
        _db.FactoryRoadNodes.AddRange(nodes);
        return Task.CompletedTask;
    }

    public Task AddRoadEdgesAsync(IEnumerable<FactoryRoadEdge> edges, CancellationToken ct = default)
    {
        _db.FactoryRoadEdges.AddRange(edges);
        return Task.CompletedTask;
    }

    public Task AddMheTypesAsync(IEnumerable<MheType> types, CancellationToken ct = default)
    {
        _db.MheTypes.AddRange(types);
        return Task.CompletedTask;
    }

    public Task AddMheAssetsAsync(IEnumerable<MheAsset> assets, CancellationToken ct = default)
    {
        _db.MheAssets.AddRange(assets);
        return Task.CompletedTask;
    }

    public Task AddDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct = default)
    {
        _db.Drivers.AddRange(drivers);
        return Task.CompletedTask;
    }

    public async Task AddDriverFactoryAssignmentsAsync(IEnumerable<DriverFactoryAssignment> assignments, CancellationToken ct = default)
    {
        var list = assignments.ToList();
        _db.DriverFactoryAssignments.AddRange(list);

        foreach (var a in list)
        {
            var exists = await _db.DriverAvailabilities.IgnoreQueryFilters()
                .AnyAsync(da => da.DriverId == a.DriverId && da.FactoryId == a.FactoryId, ct);
            if (!exists)
            {
                _db.DriverAvailabilities.Add(new DriverAvailability
                {
                    DriverId = a.DriverId,
                    FactoryId = a.FactoryId,
                    Status = DriverAvailabilityStatus.Offline,
                    IsOnline = false,
                    UpdatedAt = DateTimeOffset.UtcNow
                });
            }
        }
    }

    public Task AddDriverQualificationsAsync(IEnumerable<DriverQualification> qualifications, CancellationToken ct = default)
    {
        _db.DriverQualifications.AddRange(qualifications);
        return Task.CompletedTask;
    }
}
