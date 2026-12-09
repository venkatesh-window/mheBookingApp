using System.Globalization;
using System.Text.Json;
using CsvHelper;
using CsvHelper.Configuration;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using Factory = MHE.Domain.Entities.Factory;

namespace MHE.Application.Modules.Imports;

public interface IImportPersistenceRepository
{
    Task<Dictionary<string, Factory>> GetFactoriesByCodeAsync(CancellationToken ct = default);
    Task<Dictionary<string, FactoryLocation>> GetLocationsByCodeAsync(Guid factoryId, CancellationToken ct = default);
    Task<Dictionary<string, FactoryRoadNode>> GetRoadNodesByCodeAsync(Guid factoryId, CancellationToken ct = default);
    Task<HashSet<string>> GetRoadEdgeCodesAsync(Guid factoryId, CancellationToken ct = default);
    Task<Dictionary<string, MheType>> GetMheTypesByCodeAsync(Guid factoryId, CancellationToken ct = default);
    Task<HashSet<string>> GetAllMheAssetNumbersAsync(CancellationToken ct = default);
    Task<Dictionary<string, Driver>> GetDriversByCodeAsync(CancellationToken ct = default);
    Task<HashSet<(Guid DriverId, Guid FactoryId)>> GetDriverFactoryAssignmentKeysAsync(CancellationToken ct = default);
    Task<HashSet<(Guid DriverId, Guid FactoryId, Guid MheTypeId)>> GetDriverQualificationKeysAsync(CancellationToken ct = default);

    Task ExecuteImportTransactionAsync(
        DataImportJob job,
        Func<CancellationToken, Task> persistAction,
        CancellationToken ct = default);

    Task SaveImportJobOnlyAsync(DataImportJob job, CancellationToken ct = default);

    Task AddFactoriesAsync(IEnumerable<Factory> factories, CancellationToken ct = default);
    Task AddFactoryLocationsAsync(IEnumerable<FactoryLocation> locations, CancellationToken ct = default);
    Task AddRoadNodesAsync(IEnumerable<FactoryRoadNode> nodes, CancellationToken ct = default);
    Task AddRoadEdgesAsync(IEnumerable<FactoryRoadEdge> edges, CancellationToken ct = default);
    Task AddMheTypesAsync(IEnumerable<MheType> types, CancellationToken ct = default);
    Task AddMheAssetsAsync(IEnumerable<MheAsset> assets, CancellationToken ct = default);
    Task AddDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct = default);
    Task AddDriverFactoryAssignmentsAsync(IEnumerable<DriverFactoryAssignment> assignments, CancellationToken ct = default);
    Task AddDriverQualificationsAsync(IEnumerable<DriverQualification> qualifications, CancellationToken ct = default);
}

public sealed class DataImportService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IImportPersistenceRepository _repo;
    private readonly ICurrentFactoryContext _context;
    private readonly IFactoryRoadGraphRepository _roadGraphRepo;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public DataImportService(
        IImportPersistenceRepository repo,
        ICurrentFactoryContext context,
        IFactoryRoadGraphRepository roadGraphRepo,
        IClock clock,
        IAuditLogger audit)
    {
        _repo = repo;
        _context = context;
        _roadGraphRepo = roadGraphRepo;
        _clock = clock;
        _audit = audit;
    }

    public async Task<ImportResultDto> ImportAsync(
        ImportDatasetType datasetType,
        ImportFormat format,
        Stream payloadStream,
        bool dryRun,
        Guid? scopedFactoryIdOverride,
        CancellationToken ct = default)
    {
        var effectiveFactoryId = scopedFactoryIdOverride ?? (_context.HasFactoryScope ? _context.FactoryId : Guid.Empty);
        if (_context.HasFactoryScope && scopedFactoryIdOverride.HasValue && scopedFactoryIdOverride.Value != _context.FactoryId)
            throw new AppDomainException("CROSS_FACTORY_ACCESS_DENIED", "Cannot import into another factory outside your authorized context.", 403);

        var rawText = await ReadStreamAsync(payloadStream, ct);
        if (string.IsNullOrWhiteSpace(rawText))
            throw new AppDomainException("EMPTY_IMPORT_PAYLOAD", "Uploaded import payload is empty.", 400);

        return datasetType switch
        {
            ImportDatasetType.Factories => await ImportFactoriesAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.FactoryLocations => await ImportFactoryLocationsAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.FactoryRoadNodes => await ImportRoadNodesAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.FactoryRoadEdges => await ImportRoadEdgesAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.MheTypes => await ImportMheTypesAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.MheAssets => await ImportMheAssetsAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.Drivers => await ImportDriversAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.DriverFactoryAssignments => await ImportDriverFactoryAssignmentsAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            ImportDatasetType.DriverQualifications => await ImportDriverQualificationsAsync(format, rawText, dryRun, effectiveFactoryId, ct),
            _ => throw new AppDomainException("UNSUPPORTED_DATASET", $"Dataset '{datasetType}' is not supported.", 400)
        };
    }

    private async Task<ImportResultDto> ImportFactoriesAsync(ImportFormat format, string raw, bool dryRun, Guid auditFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<FactoryImportRowDto>(format, raw);
        var existing = await _repo.GetFactoriesByCodeAsync(ct);
        var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<Factory>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var code = r.Code?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(r.Name))
            {
                errors.Add(new(rowNum, code, "Code/Name", "REQUIRED_FIELD", "Factory Code and Name are required."));
                continue;
            }
            if (!seenCodes.Add(code) || existing.ContainsKey(code))
            {
                errors.Add(new(rowNum, code, "Code", "DUPLICATE_FACTORY_CODE", $"Duplicate factory code '{code}'."));
                continue;
            }
            if (!GeoMath.IsValidCoordinate(r.CenterLatitude, r.CenterLongitude))
            {
                errors.Add(new(rowNum, code, "CenterLatitude/CenterLongitude", "INVALID_COORDINATES", "Factory center coordinates are invalid."));
                continue;
            }
            if (r.GeofenceRadiusMeters <= 0)
            {
                errors.Add(new(rowNum, code, "GeofenceRadiusMeters", "INVALID_GEOFENCE", "GeofenceRadiusMeters must be positive."));
                continue;
            }

            var factoryId = Guid.NewGuid();
            var initialRadius = r.InitialRadiusMeters ?? 100;
            var increment = r.RadiusIncrementMeters ?? 100;
            var interval = r.ExpansionIntervalSeconds ?? 13;
            var maxRadius = r.MaxRadiusMeters ?? 1000;

            if (initialRadius <= 0 || increment <= 0 || interval <= 0 || maxRadius < initialRadius)
            {
                errors.Add(new(rowNum, code, "DispatchConfig", "INVALID_DISPATCH_CONFIG", "Radius and interval values must be positive with maxRadius >= initialRadius."));
                continue;
            }

            entities.Add(new Factory
            {
                Id = factoryId,
                Code = code.ToUpperInvariant(),
                Name = r.Name.Trim(),
                Timezone = string.IsNullOrWhiteSpace(r.Timezone) ? "UTC" : r.Timezone.Trim(),
                CenterLatitude = r.CenterLatitude,
                CenterLongitude = r.CenterLongitude,
                GeofenceRadiusMeters = r.GeofenceRadiusMeters,
                GeofencePolygonGeoJson = string.IsNullOrWhiteSpace(r.GeofencePolygonGeoJson) ? null : r.GeofencePolygonGeoJson.Trim(),
                IsActive = true,
                CreatedAt = _clock.UtcNow,
                DispatchConfig = new FactoryDispatchConfig
                {
                    FactoryId = factoryId,
                    InitialRadiusMeters = initialRadius,
                    RadiusIncrementMeters = increment,
                    ExpansionIntervalSeconds = interval,
                    MaxRadiusMeters = maxRadius,
                    RequireEmployeeDeliveryConfirmation = r.RequireEmployeeDeliveryConfirmation ?? false,
                    UpdatedAt = _clock.UtcNow
                }
            });
        }

        var jobFactoryId = auditFactoryId != Guid.Empty
            ? auditFactoryId
            : (entities.FirstOrDefault()?.Id ?? existing.Values.FirstOrDefault()?.Id ?? Guid.Empty);

        return await FinalizeImportAsync(
            ImportDatasetType.Factories,
            format,
            dryRun,
            jobFactoryId,
            rows.Count,
            entities.Count,
            errors,
            c => _repo.AddFactoriesAsync(entities, c),
            ct);
    }

    private async Task<ImportResultDto> ImportFactoryLocationsAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<FactoryLocationImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var existingByFactory = new Dictionary<Guid, Dictionary<string, FactoryLocation>>();
        var seenInBatch = new HashSet<(Guid, string)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<FactoryLocation>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var code = r.Code?.Trim() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, code, errors, out var factory))
                continue;

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(r.Name))
            {
                errors.Add(new(rowNum, code, "Code/Name", "REQUIRED_FIELD", "Location Code and Name are required."));
                continue;
            }
            if (!Enum.TryParse<LocationType>(r.LocationType, ignoreCase: true, out var locType))
            {
                errors.Add(new(rowNum, code, "LocationType", "INVALID_ENUM", $"Invalid LocationType '{r.LocationType}'."));
                continue;
            }
            if (!GeoMath.IsValidCoordinate(r.Latitude, r.Longitude))
            {
                errors.Add(new(rowNum, code, "Latitude/Longitude", "INVALID_COORDINATES", "Coordinates are out of WGS84 range."));
                continue;
            }
            if (GeoMath.HaversineMeters(factory.CenterLatitude, factory.CenterLongitude, r.Latitude, r.Longitude) > factory.GeofenceRadiusMeters)
            {
                errors.Add(new(rowNum, code, "Latitude/Longitude", "OUTSIDE_FACTORY_GEOFENCE", "Location coordinates fall outside factory geofence."));
                continue;
            }

            if (!existingByFactory.TryGetValue(factory.Id, out var existingLocs))
            {
                existingLocs = await _repo.GetLocationsByCodeAsync(factory.Id, ct);
                existingByFactory[factory.Id] = existingLocs;
            }

            if (!seenInBatch.Add((factory.Id, code.ToUpperInvariant())) || existingLocs.ContainsKey(code.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, code, "Code", "DUPLICATE_LOCATION_CODE", $"Duplicate location code '{code}' in factory '{factory.Code}'."));
                continue;
            }

            entities.Add(new FactoryLocation
            {
                FactoryId = factory.Id,
                Code = code.ToUpperInvariant(),
                Name = r.Name.Trim(),
                LocationType = locType,
                ZoneName = r.ZoneName?.Trim() ?? "GENERAL",
                Latitude = r.Latitude,
                Longitude = r.Longitude,
                LocalX = r.LocalX,
                LocalY = r.LocalY,
                IsPickupAllowed = r.IsPickupAllowed,
                IsDropAllowed = r.IsDropAllowed,
                IsActive = r.IsActive
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        return await FinalizeImportAsync(ImportDatasetType.FactoryLocations, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddFactoryLocationsAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> ImportRoadNodesAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<FactoryRoadNodeImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var existingByFactory = new Dictionary<Guid, Dictionary<string, FactoryRoadNode>>();
        var seenInBatch = new HashSet<(Guid, string)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<FactoryRoadNode>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var code = r.NodeCode?.Trim() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, code, errors, out var factory))
                continue;

            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new(rowNum, code, "NodeCode", "REQUIRED_FIELD", "NodeCode is required."));
                continue;
            }
            if (!Enum.TryParse<RoadNodeType>(r.NodeType, ignoreCase: true, out var nodeType))
            {
                errors.Add(new(rowNum, code, "NodeType", "INVALID_ENUM", $"Invalid NodeType '{r.NodeType}'."));
                continue;
            }
            if (!GeoMath.IsValidCoordinate(r.Latitude, r.Longitude))
            {
                errors.Add(new(rowNum, code, "Latitude/Longitude", "INVALID_COORDINATES", "Node coordinates are invalid."));
                continue;
            }
            if (GeoMath.HaversineMeters(factory.CenterLatitude, factory.CenterLongitude, r.Latitude, r.Longitude) > factory.GeofenceRadiusMeters)
            {
                errors.Add(new(rowNum, code, "Latitude/Longitude", "OUTSIDE_FACTORY_GEOFENCE", "Road node falls outside factory geofence."));
                continue;
            }

            if (!existingByFactory.TryGetValue(factory.Id, out var existingNodes))
            {
                existingNodes = await _repo.GetRoadNodesByCodeAsync(factory.Id, ct);
                existingByFactory[factory.Id] = existingNodes;
            }

            if (!seenInBatch.Add((factory.Id, code.ToUpperInvariant())) || existingNodes.ContainsKey(code.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, code, "NodeCode", "DUPLICATE_NODE_CODE", $"Duplicate road node code '{code}' in factory '{factory.Code}'."));
                continue;
            }

            entities.Add(new FactoryRoadNode
            {
                FactoryId = factory.Id,
                NodeCode = code.ToUpperInvariant(),
                Name = string.IsNullOrWhiteSpace(r.Name) ? code.ToUpperInvariant() : r.Name.Trim(),
                NodeType = nodeType,
                Latitude = r.Latitude,
                Longitude = r.Longitude,
                LocalX = r.LocalX,
                LocalY = r.LocalY,
                IsRestrictedZone = r.IsRestrictedZone,
                IsActive = r.IsActive
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        var result = await FinalizeImportAsync(ImportDatasetType.FactoryRoadNodes, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddRoadNodesAsync(entities, c), ct);

        if (!dryRun && result.RejectedRows == 0 && jobFactoryId != Guid.Empty)
            _roadGraphRepo.InvalidateCache(jobFactoryId);

        return result;
    }

    private async Task<ImportResultDto> ImportRoadEdgesAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<FactoryRoadEdgeImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var nodesByFactory = new Dictionary<Guid, Dictionary<string, FactoryRoadNode>>();
        var edgesByFactory = new Dictionary<Guid, HashSet<string>>();
        var seenInBatch = new HashSet<(Guid, string)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<FactoryRoadEdge>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var edgeCode = r.EdgeCode?.Trim() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, edgeCode, errors, out var factory))
                continue;

            if (string.IsNullOrWhiteSpace(edgeCode) || string.IsNullOrWhiteSpace(r.StartNodeCode) || string.IsNullOrWhiteSpace(r.EndNodeCode))
            {
                errors.Add(new(rowNum, edgeCode, "EdgeCode/Nodes", "REQUIRED_FIELD", "EdgeCode, StartNodeCode, and EndNodeCode are required."));
                continue;
            }
            if (string.Equals(r.StartNodeCode.Trim(), r.EndNodeCode.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(new(rowNum, edgeCode, "StartNodeCode/EndNodeCode", "SELF_LOOP_EDGE", "StartNodeCode and EndNodeCode cannot be identical."));
                continue;
            }
            if (r.DistanceMeters <= 0 || r.SpeedLimitMps <= 0)
            {
                errors.Add(new(rowNum, edgeCode, "DistanceMeters/SpeedLimitMps", "INVALID_EDGE_METRICS", "DistanceMeters and SpeedLimitMps must be positive."));
                continue;
            }
            if (!Enum.TryParse<RoadType>(r.RoadType, ignoreCase: true, out var roadType))
            {
                errors.Add(new(rowNum, edgeCode, "RoadType", "INVALID_ENUM", $"Invalid RoadType '{r.RoadType}'."));
                continue;
            }
            if (!Enum.TryParse<RoadStatus>(r.RoadStatus, ignoreCase: true, out var roadStatus))
            {
                errors.Add(new(rowNum, edgeCode, "RoadStatus", "INVALID_ENUM", $"Invalid RoadStatus '{r.RoadStatus}'."));
                continue;
            }

            if (!nodesByFactory.TryGetValue(factory.Id, out var factoryNodes))
            {
                factoryNodes = await _repo.GetRoadNodesByCodeAsync(factory.Id, ct);
                nodesByFactory[factory.Id] = factoryNodes;
            }
            if (!edgesByFactory.TryGetValue(factory.Id, out var existingEdges))
            {
                existingEdges = await _repo.GetRoadEdgeCodesAsync(factory.Id, ct);
                edgesByFactory[factory.Id] = existingEdges;
            }

            if (!factoryNodes.TryGetValue(r.StartNodeCode.Trim().ToUpperInvariant(), out var startNode))
            {
                errors.Add(new(rowNum, edgeCode, "StartNodeCode", "MISSING_ROAD_NODE", $"StartNodeCode '{r.StartNodeCode}' does not exist in factory '{factory.Code}'."));
                continue;
            }
            if (!factoryNodes.TryGetValue(r.EndNodeCode.Trim().ToUpperInvariant(), out var endNode))
            {
                errors.Add(new(rowNum, edgeCode, "EndNodeCode", "MISSING_ROAD_NODE", $"EndNodeCode '{r.EndNodeCode}' does not exist in factory '{factory.Code}'."));
                continue;
            }
            if (!seenInBatch.Add((factory.Id, edgeCode.ToUpperInvariant())) || existingEdges.Contains(edgeCode.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, edgeCode, "EdgeCode", "DUPLICATE_EDGE_CODE", $"Duplicate edge code '{edgeCode}' in factory '{factory.Code}'."));
                continue;
            }

            string? allowedJson = null;
            if (!string.IsNullOrWhiteSpace(r.AllowedMheTypeCodesCsv))
            {
                var codes = r.AllowedMheTypeCodesCsv
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(c => c.ToUpperInvariant())
                    .ToArray();
                allowedJson = JsonSerializer.Serialize(codes);
            }

            entities.Add(new FactoryRoadEdge
            {
                FactoryId = factory.Id,
                StartNodeId = startNode.Id,
                EndNodeId = endNode.Id,
                EdgeCode = edgeCode.ToUpperInvariant(),
                DistanceMeters = r.DistanceMeters,
                RoadType = roadType,
                IsOneWay = r.IsOneWay,
                RoadStatus = roadStatus,
                IsRestrictedZone = r.IsRestrictedZone,
                AllowedMheTypeCodesJson = allowedJson,
                MaxWeightKg = r.MaxWeightKg,
                MaxHeightMeters = r.MaxHeightMeters,
                MaxWidthMeters = r.MaxWidthMeters,
                SpeedLimitMps = r.SpeedLimitMps
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        var result = await FinalizeImportAsync(ImportDatasetType.FactoryRoadEdges, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddRoadEdgesAsync(entities, c), ct);

        if (!dryRun && result.RejectedRows == 0 && jobFactoryId != Guid.Empty)
            _roadGraphRepo.InvalidateCache(jobFactoryId);

        return result;
    }

    private async Task<ImportResultDto> ImportMheTypesAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<MheTypeImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var typesByFactory = new Dictionary<Guid, Dictionary<string, MheType>>();
        var seenInBatch = new HashSet<(Guid, string)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<MheType>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var code = r.Code?.Trim() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, code, errors, out var factory))
                continue;

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(r.Name))
            {
                errors.Add(new(rowNum, code, "Code/Name", "REQUIRED_FIELD", "MHE Type Code and Name are required."));
                continue;
            }
            if (r.MinCapacityKg <= 0 || r.MaxCapacityKg < r.MinCapacityKg || r.DefaultSpeedMps <= 0)
            {
                errors.Add(new(rowNum, code, "Capacity/Speed", "INVALID_MHE_TYPE_SPECS", "Capacities and speed must be positive with MaxCapacityKg >= MinCapacityKg."));
                continue;
            }

            if (!typesByFactory.TryGetValue(factory.Id, out var existingTypes))
            {
                existingTypes = await _repo.GetMheTypesByCodeAsync(factory.Id, ct);
                typesByFactory[factory.Id] = existingTypes;
            }

            if (!seenInBatch.Add((factory.Id, code.ToUpperInvariant())) || existingTypes.ContainsKey(code.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, code, "Code", "DUPLICATE_MHE_TYPE", $"Duplicate MHE type '{code}' in factory '{factory.Code}'."));
                continue;
            }

            entities.Add(new MheType
            {
                FactoryId = factory.Id,
                Code = code.ToUpperInvariant(),
                Name = r.Name.Trim(),
                Description = r.Description?.Trim() ?? string.Empty,
                MinCapacityKg = r.MinCapacityKg,
                MaxCapacityKg = r.MaxCapacityKg,
                DefaultSpeedMps = r.DefaultSpeedMps,
                IconKey = string.IsNullOrWhiteSpace(r.IconKey) ? "forklift" : r.IconKey.Trim(),
                SpecsJson = string.IsNullOrWhiteSpace(r.SpecsJson) ? null : r.SpecsJson.Trim(),
                IsActive = r.IsActive
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        return await FinalizeImportAsync(ImportDatasetType.MheTypes, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddMheTypesAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> ImportMheAssetsAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<MheAssetImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var existingAssets = await _repo.GetAllMheAssetNumbersAsync(ct);
        var typesByFactory = new Dictionary<Guid, Dictionary<string, MheType>>();
        var locsByFactory = new Dictionary<Guid, Dictionary<string, FactoryLocation>>();
        var seenAssetNumbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<MheAsset>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var assetNum = r.AssetNumber?.Trim() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, assetNum, errors, out var factory))
                continue;

            if (string.IsNullOrWhiteSpace(assetNum) || string.IsNullOrWhiteSpace(r.MheTypeCode))
            {
                errors.Add(new(rowNum, assetNum, "AssetNumber/MheTypeCode", "REQUIRED_FIELD", "AssetNumber and MheTypeCode are required."));
                continue;
            }
            if (!seenAssetNumbers.Add(assetNum) || existingAssets.Contains(assetNum.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, assetNum, "AssetNumber", "DUPLICATE_ASSET_NUMBER", $"Duplicate MHE asset number '{assetNum}'."));
                continue;
            }
            if (r.CapacityKg <= 0)
            {
                errors.Add(new(rowNum, assetNum, "CapacityKg", "INVALID_CAPACITY", "CapacityKg must be greater than zero."));
                continue;
            }
            if (!Enum.TryParse<MheOperationalStatus>(r.OperationalStatus, ignoreCase: true, out var opStatus))
            {
                errors.Add(new(rowNum, assetNum, "OperationalStatus", "INVALID_ENUM", $"Invalid OperationalStatus '{r.OperationalStatus}'."));
                continue;
            }
            if (!Enum.TryParse<MheAvailabilityStatus>(r.AvailabilityStatus, ignoreCase: true, out var availStatus))
            {
                errors.Add(new(rowNum, assetNum, "AvailabilityStatus", "INVALID_ENUM", $"Invalid AvailabilityStatus '{r.AvailabilityStatus}'."));
                continue;
            }
            if (opStatus != MheOperationalStatus.Operational && availStatus != MheAvailabilityStatus.Unavailable)
            {
                errors.Add(new(rowNum, assetNum, "OperationalStatus/AvailabilityStatus", "INCONSISTENT_STATUS", "Non-operational equipment must have AvailabilityStatus = Unavailable."));
                continue;
            }
            if ((r.LastLatitude.HasValue || r.LastLongitude.HasValue) &&
                (!r.LastLatitude.HasValue || !r.LastLongitude.HasValue || !GeoMath.IsValidCoordinate(r.LastLatitude.Value, r.LastLongitude.Value)))
            {
                errors.Add(new(rowNum, assetNum, "LastLatitude/LastLongitude", "INVALID_COORDINATES", "LastLatitude and LastLongitude must both be valid WGS84 coordinates."));
                continue;
            }

            if (!typesByFactory.TryGetValue(factory.Id, out var factoryTypes))
            {
                factoryTypes = await _repo.GetMheTypesByCodeAsync(factory.Id, ct);
                typesByFactory[factory.Id] = factoryTypes;
            }
            if (!factoryTypes.TryGetValue(r.MheTypeCode.Trim().ToUpperInvariant(), out var mheType))
            {
                errors.Add(new(rowNum, assetNum, "MheTypeCode", "MISSING_MHE_TYPE", $"MheTypeCode '{r.MheTypeCode}' not found in factory '{factory.Code}'."));
                continue;
            }

            Guid? homeLocationId = null;
            if (!string.IsNullOrWhiteSpace(r.HomeLocationCode))
            {
                if (!locsByFactory.TryGetValue(factory.Id, out var factoryLocs))
                {
                    factoryLocs = await _repo.GetLocationsByCodeAsync(factory.Id, ct);
                    locsByFactory[factory.Id] = factoryLocs;
                }
                if (!factoryLocs.TryGetValue(r.HomeLocationCode.Trim().ToUpperInvariant(), out var homeLoc))
                {
                    errors.Add(new(rowNum, assetNum, "HomeLocationCode", "MISSING_LOCATION", $"HomeLocationCode '{r.HomeLocationCode}' not found in factory '{factory.Code}'."));
                    continue;
                }
                homeLocationId = homeLoc.Id;
            }

            entities.Add(new MheAsset
            {
                FactoryId = factory.Id,
                MheTypeId = mheType.Id,
                AssetNumber = assetNum.ToUpperInvariant(),
                CapacityKg = r.CapacityKg,
                OperationalStatus = opStatus,
                AvailabilityStatus = availStatus,
                HomeLocationId = homeLocationId,
                LastLatitude = r.LastLatitude,
                LastLongitude = r.LastLongitude,
                AttributesJson = string.IsNullOrWhiteSpace(r.AttributesJson) ? null : r.AttributesJson.Trim(),
                UpdatedAt = _clock.UtcNow
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        return await FinalizeImportAsync(ImportDatasetType.MheAssets, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddMheAssetsAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> ImportDriversAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<DriverImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var existingDrivers = await _repo.GetDriversByCodeAsync(ct);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<Driver>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var code = r.DriverCode?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(r.DisplayName) || string.IsNullOrWhiteSpace(r.BadgeNumber))
            {
                errors.Add(new(rowNum, code, "DriverCode/DisplayName/BadgeNumber", "REQUIRED_FIELD", "DriverCode, DisplayName, and BadgeNumber are required."));
                continue;
            }
            if (!seen.Add(code) || existingDrivers.ContainsKey(code.ToUpperInvariant()))
            {
                errors.Add(new(rowNum, code, "DriverCode", "DUPLICATE_DRIVER_CODE", $"Duplicate driver code '{code}'."));
                continue;
            }

            entities.Add(new Driver
            {
                DriverCode = code.ToUpperInvariant(),
                DisplayName = r.DisplayName.Trim(),
                BadgeNumber = r.BadgeNumber.Trim(),
                IsActive = r.IsActive,
                CreatedAt = _clock.UtcNow
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, Guid.Empty, factories);
        return await FinalizeImportAsync(ImportDatasetType.Drivers, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddDriversAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> ImportDriverFactoryAssignmentsAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<DriverFactoryAssignmentImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var drivers = await _repo.GetDriversByCodeAsync(ct);
        var existingKeys = await _repo.GetDriverFactoryAssignmentKeysAsync(ct);
        var seenKeys = new HashSet<(Guid, Guid)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<DriverFactoryAssignment>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var dCode = r.DriverCode?.Trim().ToUpperInvariant() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, dCode, errors, out var factory))
                continue;

            if (!drivers.TryGetValue(dCode, out var driver))
            {
                errors.Add(new(rowNum, dCode, "DriverCode", "MISSING_DRIVER", $"Driver '{r.DriverCode}' does not exist."));
                continue;
            }
            if (!seenKeys.Add((driver.Id, factory.Id)) || existingKeys.Contains((driver.Id, factory.Id)))
            {
                errors.Add(new(rowNum, dCode, "DriverCode/FactoryCode", "DUPLICATE_ASSIGNMENT", $"Driver '{dCode}' is already assigned to factory '{factory.Code}'."));
                continue;
            }

            entities.Add(new DriverFactoryAssignment
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                IsPrimary = r.IsPrimary,
                IsActive = r.IsActive,
                AssignedAt = _clock.UtcNow
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        return await FinalizeImportAsync(ImportDatasetType.DriverFactoryAssignments, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddDriverFactoryAssignmentsAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> ImportDriverQualificationsAsync(ImportFormat format, string raw, bool dryRun, Guid scopedFactoryId, CancellationToken ct)
    {
        var rows = ParseRows<DriverQualificationImportRowDto>(format, raw);
        var factories = await _repo.GetFactoriesByCodeAsync(ct);
        var drivers = await _repo.GetDriversByCodeAsync(ct);
        var typesByFactory = new Dictionary<Guid, Dictionary<string, MheType>>();
        var existingKeys = await _repo.GetDriverQualificationKeysAsync(ct);
        var seenKeys = new HashSet<(Guid, Guid, Guid)>();
        var errors = new List<ImportRowErrorDto>();
        var entities = new List<DriverQualification>();

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 1;
            var dCode = r.DriverCode?.Trim().ToUpperInvariant() ?? string.Empty;
            var fCode = r.FactoryCode?.Trim().ToUpperInvariant() ?? string.Empty;
            var tCode = r.MheTypeCode?.Trim().ToUpperInvariant() ?? string.Empty;

            if (!TryResolveFactory(factories, fCode, scopedFactoryId, rowNum, dCode, errors, out var factory))
                continue;

            if (!drivers.TryGetValue(dCode, out var driver))
            {
                errors.Add(new(rowNum, dCode, "DriverCode", "MISSING_DRIVER", $"Driver '{r.DriverCode}' does not exist."));
                continue;
            }
            if (!typesByFactory.TryGetValue(factory.Id, out var factoryTypes))
            {
                factoryTypes = await _repo.GetMheTypesByCodeAsync(factory.Id, ct);
                typesByFactory[factory.Id] = factoryTypes;
            }
            if (!factoryTypes.TryGetValue(tCode, out var mheType))
            {
                errors.Add(new(rowNum, dCode, "MheTypeCode", "MISSING_MHE_TYPE", $"MHE type '{r.MheTypeCode}' does not exist in factory '{factory.Code}'."));
                continue;
            }
            if (r.ValidUntil.HasValue && r.ValidUntil.Value < r.ValidFrom)
            {
                errors.Add(new(rowNum, dCode, "ValidUntil", "INVALID_DATE_RANGE", "ValidUntil cannot precede ValidFrom."));
                continue;
            }
            if (!seenKeys.Add((driver.Id, factory.Id, mheType.Id)) || existingKeys.Contains((driver.Id, factory.Id, mheType.Id)))
            {
                errors.Add(new(rowNum, dCode, "DriverCode/MheTypeCode", "DUPLICATE_QUALIFICATION", $"Qualification '{dCode}/{tCode}' already exists in factory '{factory.Code}'."));
                continue;
            }

            entities.Add(new DriverQualification
            {
                DriverId = driver.Id,
                FactoryId = factory.Id,
                MheTypeId = mheType.Id,
                CertificationCode = string.IsNullOrWhiteSpace(r.CertificationCode) ? $"CERT-{tCode}" : r.CertificationCode.Trim(),
                ValidFrom = r.ValidFrom.ToUniversalTime(),
                ValidUntil = r.ValidUntil?.ToUniversalTime(),
                IsActive = r.IsActive
            });
        }

        var jobFactoryId = ResolveJobFactoryId(scopedFactoryId, entities.Select(e => e.FactoryId).FirstOrDefault(), factories);
        return await FinalizeImportAsync(ImportDatasetType.DriverQualifications, format, dryRun, jobFactoryId, rows.Count, entities.Count, errors,
            c => _repo.AddDriverQualificationsAsync(entities, c), ct);
    }

    private async Task<ImportResultDto> FinalizeImportAsync(
        ImportDatasetType datasetType,
        ImportFormat format,
        bool dryRun,
        Guid jobFactoryId,
        int totalRows,
        int validRows,
        List<ImportRowErrorDto> errors,
        Func<CancellationToken, Task> persistEntities,
        CancellationToken ct)
    {
        var hasErrors = errors.Count > 0;
        var status = dryRun
            ? (hasErrors ? ImportJobStatus.FailedValidation : ImportJobStatus.PreviewCompleted)
            : (hasErrors ? ImportJobStatus.FailedValidation : ImportJobStatus.Succeeded);

        var job = new DataImportJob
        {
            FactoryId = jobFactoryId,
            DatasetType = datasetType,
            Format = format,
            Status = status,
            TotalRows = totalRows,
            AcceptedRows = hasErrors && !dryRun ? 0 : validRows,
            RejectedRows = errors.Count,
            ErrorSummaryJson = hasErrors ? JsonSerializer.Serialize(errors) : null,
            CreatedAt = _clock.UtcNow,
            CompletedAt = _clock.UtcNow
        };

        if (jobFactoryId != Guid.Empty)
        {
            if (dryRun || hasErrors)
            {
                await _repo.SaveImportJobOnlyAsync(job, ct);
            }
            else
            {
                await _repo.ExecuteImportTransactionAsync(job, persistEntities, ct);
            }

            await _audit.LogAsync(
                jobFactoryId,
                ActorType.FactoryAdmin,
                _context.DeviceOrStationCode ?? "IMPORT_PIPELINE",
                dryRun ? "DATA_IMPORT_PREVIEW" : "DATA_IMPORT_EXECUTED",
                "DataImportJob",
                job.Id.ToString(),
                outcome: hasErrors ? "VALIDATION_FAILED" : "SUCCESS",
                metadata: new { datasetType = datasetType.ToString(), totalRows, acceptedRows = job.AcceptedRows, rejectedRows = errors.Count },
                ct: ct);
        }

        return new ImportResultDto(
            job.Id,
            jobFactoryId,
            datasetType.ToSnakeUpper(),
            format.ToSnakeUpper(),
            dryRun,
            status.ToSnakeUpper(),
            totalRows,
            job.AcceptedRows,
            errors.Count,
            errors);
    }

    private static bool TryResolveFactory(
        Dictionary<string, Factory> factories,
        string factoryCode,
        Guid scopedFactoryId,
        int rowNum,
        string identifier,
        List<ImportRowErrorDto> errors,
        out Factory factory)
    {
        factory = null!;
        if (string.IsNullOrWhiteSpace(factoryCode) || !factories.TryGetValue(factoryCode, out var resolved))
        {
            errors.Add(new(rowNum, identifier, "FactoryCode", "MISSING_FACTORY", $"FactoryCode '{factoryCode}' does not exist."));
            return false;
        }
        if (scopedFactoryId != Guid.Empty && resolved.Id != scopedFactoryId)
        {
            errors.Add(new(rowNum, identifier, "FactoryCode", "CROSS_FACTORY_IMPORT_FORBIDDEN", $"FactoryCode '{factoryCode}' belongs to another factory."));
            return false;
        }
        factory = resolved;
        return true;
    }

    private static Guid ResolveJobFactoryId(Guid scopedFactoryId, Guid candidateId, Dictionary<string, Factory> factories)
    {
        if (scopedFactoryId != Guid.Empty) return scopedFactoryId;
        if (candidateId != Guid.Empty) return candidateId;
        return factories.Values.FirstOrDefault()?.Id ?? Guid.Empty;
    }

    private static List<T> ParseRows<T>(ImportFormat format, string raw)
    {
        try
        {
            if (format == ImportFormat.Json)
            {
                var list = JsonSerializer.Deserialize<List<T>>(raw, JsonOptions);
                return list ?? throw new AppDomainException("INVALID_JSON", "JSON payload must be an array of import records.", 400);
            }

            using var reader = new StringReader(raw);
            var cfg = new CsvConfiguration(CultureInfo.InvariantCulture)
            {
                HeaderValidated = null,
                MissingFieldFound = null,
                TrimOptions = TrimOptions.Trim
            };
            using var csv = new CsvReader(reader, cfg);
            return csv.GetRecords<T>().ToList();
        }
        catch (AppDomainException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new AppDomainException("IMPORT_PARSE_ERROR", $"Failed to parse {format} import payload: {ex.Message}", 400);
        }
    }

    private static async Task<string> ReadStreamAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, leaveOpen: true);
        return await reader.ReadToEndAsync(ct);
    }
}
