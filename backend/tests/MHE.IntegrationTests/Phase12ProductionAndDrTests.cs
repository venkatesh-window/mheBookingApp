using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using MHE.Application.DTOs;
using MHE.Application.Modules.Integrations;
using MHE.Application.Modules.Verification;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;
using Xunit.Abstractions;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase12ProductionAndDrTests
{
    private const string PgBinDir = @"C:\Program Files\PostgreSQL\18\bin";
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;
    private readonly ITestOutputHelper _output;

    public Phase12ProductionAndDrTests(PostgresTestClusterFixture pg, ITestOutputHelper output)
    {
        _pg = pg;
        _output = output;
    }

    private sealed class StubHostEnv(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "MHE.API";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Fact]
    public async Task ProductionGuard_RejectsWeakSecretsOrWildcardCors_And_HealthReadinessSucceeds()
    {
        var prodEnv = new StubHostEnv("Production");

        // 1. Weak signing key fails fast in Production
        var weakGuard = new ProductionSafetyValidatorHostedService(
            prodEnv,
            new EnterpriseAuthOptions { AllowHs256TestKey = false },
            new EnterpriseIntegrationsOptions(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "https://mhe.plant.local"
            }).Build(),
            Options.Create(new ContextAuthOptions
            {
                SigningKey = "short-key",
                AdminBootstrapKey = "valid-admin-bootstrap-key-12345"
            }),
            new OtpSecurityOptions { Pepper = "valid-pepper-value-123456" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => weakGuard.StartAsync(CancellationToken.None));

        // 2. Wildcard CORS fails fast in Production
        var wildcardGuard = new ProductionSafetyValidatorHostedService(
            prodEnv,
            new EnterpriseAuthOptions { AllowHs256TestKey = false },
            new EnterpriseIntegrationsOptions(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "*"
            }).Build(),
            Options.Create(new ContextAuthOptions
            {
                SigningKey = new string('K', 40),
                AdminBootstrapKey = "valid-admin-bootstrap-key-12345"
            }),
            new OtpSecurityOptions { Pepper = "valid-pepper-value-123456" });
        await Assert.ThrowsAsync<InvalidOperationException>(() => wildcardGuard.StartAsync(CancellationToken.None));

        // 3. Valid Production configuration passes startup validation cleanly
        var strongGuard = new ProductionSafetyValidatorHostedService(
            prodEnv,
            new EnterpriseAuthOptions { AllowHs256TestKey = false },
            new EnterpriseIntegrationsOptions(),
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = "https://mhe.plant.local"
            }).Build(),
            Options.Create(new ContextAuthOptions
            {
                SigningKey = new string('K', 40),
                AdminBootstrapKey = "strong-prod-bootstrap-key-value-2026"
            }),
            new OtpSecurityOptions { Pepper = "strong-prod-otp-pepper-value-2026" });
        await strongGuard.StartAsync(CancellationToken.None);

        // 4. Live + Readiness health probes report 200 Healthy with active DynamicDispatchWorker
        await using var api = _pg.CreateApiFactory(enableWorkers: true);
        using var client = api.CreateClient();
        await Task.Delay(300);

        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        var combined = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, combined.StatusCode);
    }

    [Fact]
    public async Task PostgresBackupAndRestore_PreservesFullSchemaAndExactRowParity()
    {
        var pgDump = Path.Combine(PgBinDir, "pg_dump.exe");
        var pgRestore = Path.Combine(PgBinDir, "pg_restore.exe");
        var createdb = Path.Combine(PgBinDir, "createdb.exe");
        var dropdb = Path.Combine(PgBinDir, "dropdb.exe");

        Assert.True(File.Exists(pgDump), $"pg_dump.exe missing at {pgDump}");
        Assert.True(File.Exists(pgRestore), $"pg_restore.exe missing at {pgRestore}");

        await using var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        // Seed fresh identifiable dataset right before taking pg_dump
        var facCode = $"P12DR_{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        var fac = (await (await admin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            facCode, "Phase 12 DR Plant", "UTC", 28.501, 77.201, 2000, IsPilot: true))).Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        var mheType = (await (await admin.PostAsJsonAsync($"/api/v1/admin/mhe/types?factoryId={fac.Id}",
            new UpsertMheTypeRequestDto("FL_DR", "Forklift DR", "5T", 500, 5000, 2.8))).Content.ReadFromJsonAsync<AdminMheTypeDto>(JsonOpts))!;

        await admin.PostAsJsonAsync($"/api/v1/admin/mhe/assets?factoryId={fac.Id}",
            new UpsertMheAssetRequestDto(mheType.Id, "FL-DR-01", 5000m));

        var srcCounts = await CaptureFactoryRowCountsAsync(_pg.ConnectionString, fac.Id);
        Assert.Equal(1, srcCounts.Factories);
        Assert.Equal(1, srcCounts.MheTypes);
        Assert.Equal(1, srcCounts.MheAssets);
        Assert.True(srcCounts.AuditLogs >= 1);

        var csb = new NpgsqlConnectionStringBuilder(_pg.ConnectionString);
        var host = csb.Host ?? "127.0.0.1";
        var port = csb.Port;
        var user = csb.Username ?? "postgres";
        var srcDb = csb.Database ?? "mhe_test";
        var restoreDb = $"mhe_dr_{Guid.NewGuid():N}"[..20];
        var dumpFile = Path.Combine(Path.GetTempPath(), $"{restoreDb}.dump");

        try
        {
            var swDump = Stopwatch.StartNew();
            await RunCliAsync(pgDump, $"-h {host} -p {port} -U {user} -F c -b -f \"{dumpFile}\" {srcDb}", csb.Password);
            swDump.Stop();

            Assert.True(File.Exists(dumpFile));
            var dumpSize = new FileInfo(dumpFile).Length;
            Assert.True(dumpSize > 10_000, "Backup archive should contain schema and table data.");

            var swRestore = Stopwatch.StartNew();
            await RunCliAsync(createdb, $"-h {host} -p {port} -U {user} {restoreDb}", csb.Password);
            await RunCliAsync(pgRestore, $"-h {host} -p {port} -U {user} -d {restoreDb} --no-owner --no-privileges \"{dumpFile}\"", csb.Password);
            swRestore.Stop();

            var restoreCsb = new NpgsqlConnectionStringBuilder(_pg.ConnectionString) { Database = restoreDb };
            var dstCounts = await CaptureFactoryRowCountsAsync(restoreCsb.ConnectionString, fac.Id);

            Assert.Equal(srcCounts, dstCounts);
            _output.WriteLine($"DR_VERIFIED: SourceDb={srcDb} RestoreDb={restoreDb} BackupMs={swDump.ElapsedMilliseconds} RestoreMs={swRestore.ElapsedMilliseconds} DumpBytes={dumpSize} Rows=(Factories={dstCounts.Factories},Bookings={dstCounts.TotalDbBookings},Audits={dstCounts.AuditLogs})");
        }
        finally
        {
            await RunCliAsync(dropdb, $"-h {host} -p {port} -U {user} --if-exists -f {restoreDb}", csb.Password, ignoreFailure: true);
            if (File.Exists(dumpFile)) File.Delete(dumpFile);
        }
    }

    [Fact]
    public async Task ConcurrentLoadAndLatencyBenchmark_MeasuresRealThroughputAndP95Latency()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Serilog:MinimumLevel:Default"] = "Warning",
                ["Serilog:MinimumLevel:Override:Microsoft.AspNetCore"] = "Warning",
                ["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command"] = "Warning"
            });
        using var admin = api.CreateAdminClient();

        var facCode = $"P12LD_{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        var fac = (await (await admin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            facCode, "Phase 12 Load Plant", "UTC", 28.501, 77.201, 2000))).Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        var mheType = (await (await admin.PostAsJsonAsync($"/api/v1/admin/mhe/types?factoryId={fac.Id}",
            new UpsertMheTypeRequestDto("FL_LD", "Forklift Load", "5T", 500, 5000, 3.0))).Content.ReadFromJsonAsync<AdminMheTypeDto>(JsonOpts))!;

        var pickup = (await (await admin.PostAsJsonAsync($"/api/v1/admin/locations?factoryId={fac.Id}",
            new UpsertFactoryLocationRequestDto("LD_PICK", "Load Pickup", "BAY", "Z1", 28.5010, 77.2010, true, true))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;
        var drop = (await (await admin.PostAsJsonAsync($"/api/v1/admin/locations?factoryId={fac.Id}",
            new UpsertFactoryLocationRequestDto("LD_DROP", "Load Drop", "DOCK", "Z2", 28.5025, 77.2025, true, true))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;

        var n1 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/road-nodes?factoryId={fac.Id}",
            new UpsertRoadNodeRequestDto("LD_N1", "N1", "INTERSECTION", 28.5010, 77.2010, false))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;
        var n2 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/road-nodes?factoryId={fac.Id}",
            new UpsertRoadNodeRequestDto("LD_N2", "N2", "INTERSECTION", 28.5025, 77.2025, false))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;
        await admin.PostAsJsonAsync($"/api/v1/admin/road-edges?factoryId={fac.Id}",
            new UpsertRoadEdgeRequestDto(n1.Id, n2.Id, "LD_E1", 3.5, "MAIN_AISLE", false, "OPEN"));

        await admin.PostAsJsonAsync($"/api/v1/admin/mhe/assets?factoryId={fac.Id}",
            new UpsertMheAssetRequestDto(mheType.Id, "FL-LD-01", 5000m));
        var drv = (await (await admin.PostAsJsonAsync($"/api/v1/admin/drivers?factoryId={fac.Id}",
            new UpsertDriverRequestDto("DRV-LD-01", "Load Driver", "B-LD-01", true))).Content.ReadFromJsonAsync<AdminDriverDto>(JsonOpts))!;
        await admin.PostAsJsonAsync($"/api/v1/admin/drivers/{drv.DriverId}/qualifications?factoryId={fac.Id}",
            new AddDriverQualificationRequestDto(mheType.Id, "CERT-LD-01"));

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new { factoryId = fac.Id, contextType = "USER_PORTAL", deviceOrStationCode = "KIOSK-LD" }))
            .Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var driverToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new { factoryId = fac.Id, contextType = "DRIVER_PORTAL", driverId = drv.DriverId, deviceOrStationCode = "TAB-LD" }))
            .Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var userClient = api.CreateContextClient(userToken);
        using var driverClient = api.CreateContextClient(driverToken);

        await driverClient.PutAsJsonAsync("/api/v1/driver/availability", new { isOnline = true, status = "AVAILABLE", latitude = 28.5010, longitude = 77.2010 });

        // Warmup 1 request per endpoint so EF Core compiled query cache / JIT isn't conflated with steady-state concurrency
        (await userClient.GetAsync("/api/v1/factory/locations")).EnsureSuccessStatusCode();
        (await admin.GetAsync($"/api/v1/admin/dashboard?factoryId={fac.Id}")).EnsureSuccessStatusCode();
        var warmBooking = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 1000m, "IMMEDIATE", null, 30, "KIOSK-LD-WARM",
            new BookingLocationInputDto(pickup.Id, pickup.Name, pickup.Latitude, pickup.Longitude),
            new BookingLocationInputDto(drop.Id, drop.Name, drop.Latitude, drop.Longitude),
            "Warmup"));
        warmBooking.EnsureSuccessStatusCode();
        (await driverClient.PostAsJsonAsync("/api/v1/tracking/location", new
        {
            pointId = Guid.NewGuid(),
            latitude = 28.5010,
            longitude = 77.2010,
            accuracyMeters = 6.5,
            speedMps = 2.5,
            headingDeg = 0.0,
            clientTimestampUtc = DateTimeOffset.UtcNow
        })).EnsureSuccessStatusCode();

        var proc = Process.GetCurrentProcess();
        var memBeforeMb = proc.WorkingSet64 / (1024.0 * 1024.0);

        // Phase A: 40 concurrent reads (factory context + locations + dashboard)
        var readLatencies = new List<double>();
        var totalSw = Stopwatch.StartNew();
        var readTasks = Enumerable.Range(0, 40).Select(async i =>
        {
            var sw = Stopwatch.StartNew();
            var r = i % 2 == 0
                ? await userClient.GetAsync("/api/v1/factory/locations")
                : await admin.GetAsync($"/api/v1/admin/dashboard?factoryId={fac.Id}");
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return sw.Elapsed.TotalMilliseconds;
        });
        readLatencies.AddRange(await Task.WhenAll(readTasks));

        // Phase B: 15 concurrent booking creations
        var bookingTasks = Enumerable.Range(0, 15).Select(async i =>
        {
            var sw = Stopwatch.StartNew();
            var r = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
                mheType.Id, 1000m, "IMMEDIATE", null, 30, $"KIOSK-LD-{i}",
                new BookingLocationInputDto(pickup.Id, pickup.Name, pickup.Latitude, pickup.Longitude),
                new BookingLocationInputDto(drop.Id, drop.Name, drop.Latitude, drop.Longitude),
                $"Load test {i}"));
            sw.Stop();
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            return sw.Elapsed.TotalMilliseconds;
        });
        var bookingLatencies = (await Task.WhenAll(bookingTasks)).ToList();

        // Phase C: 15 concurrent GPS tracking pipeline pings (Kalman + HMM)
        var gpsLatencies = new List<double>();
        var gpsTasks = Enumerable.Range(0, 15).Select(async i =>
        {
            var sw = Stopwatch.StartNew();
            var r = await driverClient.PostAsJsonAsync("/api/v1/tracking/location", new
            {
                pointId = Guid.NewGuid(),
                latitude = 28.5010 + i * 0.00005,
                longitude = 77.2010,
                accuracyMeters = 6.5,
                speedMps = 2.5,
                headingDeg = 0.0,
                clientTimestampUtc = DateTimeOffset.UtcNow.AddMilliseconds(i * 100)
            });
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            return sw.Elapsed.TotalMilliseconds;
        });
        gpsLatencies.AddRange(await Task.WhenAll(gpsTasks));
        totalSw.Stop();

        proc.Refresh();
        var memAfterMb = proc.WorkingSet64 / (1024.0 * 1024.0);

        double Pct(List<double> xs, double p)
        {
            xs.Sort();
            return Math.Round(xs[Math.Clamp((int)Math.Ceiling(p * xs.Count) - 1, 0, xs.Count - 1)], 2);
        }

        var throughput = Math.Round(70.0 / Math.Max(0.001, totalSw.Elapsed.TotalSeconds), 2);
        _output.WriteLine($"BENCHMARK_RESULTS: TotalOps=70 TotalMs={totalSw.ElapsedMilliseconds} ThroughputOpsSec={throughput} ReadP50Ms={Pct(readLatencies, 0.5)} ReadP95Ms={Pct(readLatencies, 0.95)} BookingCreateP50Ms={Pct(bookingLatencies, 0.5)} BookingCreateP95Ms={Pct(bookingLatencies, 0.95)} TrackingGpsP50Ms={Pct(gpsLatencies, 0.5)} TrackingGpsP95Ms={Pct(gpsLatencies, 0.95)} MemBeforeMb={memBeforeMb:F1} MemAfterMb={memAfterMb:F1}");

        Assert.True(Pct(readLatencies, 0.95) < 2500);
        Assert.True(Pct(bookingLatencies, 0.95) < 2500);
        Assert.True(Pct(gpsLatencies, 0.95) < 2000);
    }

    private sealed record DrParityCounts(int Factories, int MheTypes, int MheAssets, int AuditLogs, int TotalDbBookings);

    private static async Task<DrParityCounts> CaptureFactoryRowCountsAsync(string connStr, Guid factoryId)
    {
        var opts = new DbContextOptionsBuilder<MheDbContext>().UseNpgsql(connStr).Options;
        await using var db = new MheDbContext(opts);
        return new DrParityCounts(
            await db.Factories.IgnoreQueryFilters().CountAsync(f => f.Id == factoryId),
            await db.MheTypes.IgnoreQueryFilters().CountAsync(t => t.FactoryId == factoryId),
            await db.MheAssets.IgnoreQueryFilters().CountAsync(a => a.FactoryId == factoryId),
            await db.AuditLogs.IgnoreQueryFilters().CountAsync(l => l.FactoryId == factoryId),
            await db.Bookings.IgnoreQueryFilters().CountAsync());
    }

    private static async Task RunCliAsync(string exePath, string arguments, string? password, bool ignoreFailure = false)
    {
        var psi = new ProcessStartInfo(exePath, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(password))
            psi.Environment["PGPASSWORD"] = password;

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {exePath}");
        var stdout = await p.StandardOutput.ReadToEndAsync();
        var stderr = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if (!ignoreFailure && p.ExitCode != 0)
        {
            throw new InvalidOperationException($"CLI failed ({p.ExitCode}): {exePath} {arguments}\n{stdout}\n{stderr}");
        }
    }
}
