using System.Text;
using MHE.Application.Common;
using MHE.Application.Modules.Imports;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.UnitTests;

public sealed class DataImportServiceUnitTests
{
    [Fact]
    public async Task ImportMheAssetsCsv_DetectsDuplicatesAndInconsistentStatus_RejectsTransaction()
    {
        var factoryId = Guid.NewGuid();
        var mheTypeId = Guid.NewGuid();
        var repo = new StubImportRepo(factoryId, mheTypeId);
        var svc = CreateService(repo, factoryId);

        const string csv = """
            FactoryCode,MheTypeCode,AssetNumber,CapacityKg,OperationalStatus,AvailabilityStatus
            FAC_A,FL3T,AST-01,3000,Operational,Available
            FAC_A,FL3T,AST-01,3000,Operational,Available
            FAC_A,FL3T,AST-02,2500,Maintenance,Available
            FAC_A,FL3T,AST-03,-100,Operational,Available
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var res = await svc.ImportAsync(ImportDatasetType.MheAssets, ImportFormat.Csv, stream, dryRun: false, factoryId);

        Assert.Equal("FAILED_VALIDATION", res.Status);
        Assert.Equal(4, res.TotalRows);
        Assert.Equal(3, res.RejectedRows);
        Assert.Equal(0, res.AcceptedRows);
        Assert.False(repo.CommittedTransaction);
        Assert.Contains(res.Errors, e => e.ErrorCode == "DUPLICATE_ASSET_NUMBER");
        Assert.Contains(res.Errors, e => e.ErrorCode == "INCONSISTENT_STATUS");
        Assert.Contains(res.Errors, e => e.ErrorCode == "INVALID_CAPACITY");
    }

    [Fact]
    public async Task ImportRoadEdgesCsv_SelfLoopAndMissingNode_AreReportedRowByRow()
    {
        var factoryId = Guid.NewGuid();
        var repo = new StubImportRepo(factoryId, Guid.NewGuid());
        var svc = CreateService(repo, factoryId);

        const string csv = """
            FactoryCode,EdgeCode,StartNodeCode,EndNodeCode,DistanceMeters,RoadType,IsOneWay,RoadStatus,SpeedLimitMps
            FAC_A,E1,N1,N1,50,MainAisle,false,Open,3.0
            FAC_A,E2,N1,N_UNKNOWN,50,MainAisle,false,Open,3.0
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var res = await svc.ImportAsync(ImportDatasetType.FactoryRoadEdges, ImportFormat.Csv, stream, dryRun: true, factoryId);

        Assert.Equal("FAILED_VALIDATION", res.Status);
        Assert.Contains(res.Errors, e => e.ErrorCode == "SELF_LOOP_EDGE");
        Assert.Contains(res.Errors, e => e.ErrorCode == "MISSING_ROAD_NODE");
    }

    [Fact]
    public async Task ImportFactoryLocations_CrossFactoryPayload_IsBlockedByFactoryContext()
    {
        var authorizedFactoryId = Guid.NewGuid();
        var repo = new StubImportRepo(authorizedFactoryId, Guid.NewGuid());
        var svc = CreateService(repo, authorizedFactoryId);

        const string json = """
            [
              {
                "factoryCode": "FAC_OTHER",
                "code": "LOC1",
                "name": "Other Factory Dock",
                "locationType": "Dock",
                "zoneName": "Z1",
                "latitude": 0.0,
                "longitude": 0.0
              }
            ]
            """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var res = await svc.ImportAsync(ImportDatasetType.FactoryLocations, ImportFormat.Json, stream, dryRun: false, null);

        Assert.Equal(1, res.RejectedRows);
        Assert.Contains(res.Errors, e => e.ErrorCode == "CROSS_FACTORY_IMPORT_FORBIDDEN");
    }

    private static DataImportService CreateService(StubImportRepo repo, Guid factoryId) =>
        new(repo, new StubContext(factoryId), new StubGraphRepo(), new StubClock(), new StubAudit());

    private sealed class StubContext : ICurrentFactoryContext
    {
        public StubContext(Guid fid) => FactoryId = fid;
        public bool IsAuthenticated => true;
        public bool HasFactoryScope => true;
        public Guid FactoryId { get; }
        public ContextType? ContextType => MHE.Domain.Enums.ContextType.FactoryAdmin;
        public AdminRole? AdminRole => MHE.Domain.Enums.AdminRole.FactoryAdmin;
        public Guid? ProvisionedContextId => Guid.NewGuid();
        public Guid? DriverId => null;
        public string? DeviceOrStationCode => "UNIT_TEST";
    }

    private sealed class StubClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    }

    private sealed class StubAudit : IAuditLogger
    {
        public Task LogAsync(Guid factoryId, ActorType actorType, string actorId, string action, string entityType, string entityId, string outcome = "SUCCESS", object? metadata = null, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class StubGraphRepo : IFactoryRoadGraphRepository
    {
        public Task<RoadGraph> GetFactoryGraphAsync(Guid factoryId, CancellationToken ct = default) => Task.FromResult(new RoadGraph(factoryId, new Dictionary<Guid, RoadNodeModel>(), []));
        public Task<FactoryRoadEdge?> GetEdgeByIdAsync(Guid factoryId, Guid edgeId, CancellationToken ct = default) => Task.FromResult<FactoryRoadEdge?>(null);
        public Task<bool> UpdateEdgeStatusAsync(Guid factoryId, Guid edgeId, RoadStatus status, CancellationToken ct = default) => Task.FromResult(false);
        public void InvalidateCache(Guid factoryId) { }
    }

    private sealed class StubImportRepo : IImportPersistenceRepository
    {
        private readonly Guid _factoryId;
        private readonly Guid _mheTypeId;
        public bool CommittedTransaction { get; private set; }

        public StubImportRepo(Guid factoryId, Guid mheTypeId)
        {
            _factoryId = factoryId;
            _mheTypeId = mheTypeId;
        }

        public Task<Dictionary<string, Factory>> GetFactoriesByCodeAsync(CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<string, Factory>(StringComparer.OrdinalIgnoreCase)
            {
                ["FAC_A"] = new Factory { Id = _factoryId, Code = "FAC_A", Name = "Factory A", CenterLatitude = 0, CenterLongitude = 0, GeofenceRadiusMeters = 1000 },
                ["FAC_OTHER"] = new Factory { Id = Guid.NewGuid(), Code = "FAC_OTHER", Name = "Other", CenterLatitude = 0, CenterLongitude = 0, GeofenceRadiusMeters = 1000 }
            });

        public Task<Dictionary<string, FactoryLocation>> GetLocationsByCodeAsync(Guid factoryId, CancellationToken ct = default) => Task.FromResult(new Dictionary<string, FactoryLocation>());
        public Task<Dictionary<string, FactoryRoadNode>> GetRoadNodesByCodeAsync(Guid factoryId, CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<string, FactoryRoadNode>(StringComparer.OrdinalIgnoreCase)
            {
                ["N1"] = new FactoryRoadNode { Id = Guid.NewGuid(), FactoryId = _factoryId, NodeCode = "N1" }
            });
        public Task<HashSet<string>> GetRoadEdgeCodesAsync(Guid factoryId, CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
        public Task<Dictionary<string, MheType>> GetMheTypesByCodeAsync(Guid factoryId, CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<string, MheType>(StringComparer.OrdinalIgnoreCase)
            {
                ["FL3T"] = new MheType { Id = _mheTypeId, FactoryId = _factoryId, Code = "FL3T", Name = "Forklift 3T" }
            });
        public Task<HashSet<string>> GetAllMheAssetNumbersAsync(CancellationToken ct = default) => Task.FromResult(new HashSet<string>());
        public Task<Dictionary<string, Driver>> GetDriversByCodeAsync(CancellationToken ct = default) => Task.FromResult(new Dictionary<string, Driver>());
        public Task<HashSet<(Guid, Guid)>> GetDriverFactoryAssignmentKeysAsync(CancellationToken ct = default) => Task.FromResult(new HashSet<(Guid, Guid)>());
        public Task<HashSet<(Guid, Guid, Guid)>> GetDriverQualificationKeysAsync(CancellationToken ct = default) => Task.FromResult(new HashSet<(Guid, Guid, Guid)>());

        public Task ExecuteImportTransactionAsync(DataImportJob job, Func<CancellationToken, Task> persistAction, CancellationToken ct = default)
        {
            CommittedTransaction = true;
            return Task.CompletedTask;
        }
        public Task SaveImportJobOnlyAsync(DataImportJob job, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddFactoriesAsync(IEnumerable<Factory> factories, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddFactoryLocationsAsync(IEnumerable<FactoryLocation> locations, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddRoadNodesAsync(IEnumerable<FactoryRoadNode> nodes, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddRoadEdgesAsync(IEnumerable<FactoryRoadEdge> edges, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMheTypesAsync(IEnumerable<MheType> types, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddMheAssetsAsync(IEnumerable<MheAsset> assets, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddDriversAsync(IEnumerable<Driver> drivers, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddDriverFactoryAssignmentsAsync(IEnumerable<DriverFactoryAssignment> assignments, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddDriverQualificationsAsync(IEnumerable<DriverQualification> qualifications, CancellationToken ct = default) => Task.CompletedTask;
    }
}
