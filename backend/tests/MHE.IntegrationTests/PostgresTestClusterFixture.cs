using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MHE.Infrastructure.Persistence;

namespace MHE.IntegrationTests;

public sealed class PostgresTestClusterFixture : IAsyncLifetime
{
    private const string PgBinDir = @"C:\Program Files\PostgreSQL\18\bin";
    private string? _tempDataDir;
    private int _port;
    private bool _ownsCluster;

    public string ConnectionString { get; private set; } = string.Empty;
    public const string SigningKey = "integration-test-signing-key-32-chars-minimum-value!!";
    public const string AdminBootstrapKey = "integration-admin-bootstrap-key-secret";

    public async Task InitializeAsync()
    {
        var envConn = Environment.GetEnvironmentVariable("MHE_TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            ConnectionString = envConn;
            _ownsCluster = false;
        }
        else
        {
            _port = GetFreeTcpPort();
            _tempDataDir = Path.Combine(Path.GetTempPath(), $"mhe_pg_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDataDir);

            var initDbExe = Path.Combine(PgBinDir, "initdb.exe");
            var pgCtlExe = Path.Combine(PgBinDir, "pg_ctl.exe");
            var createdbExe = Path.Combine(PgBinDir, "createdb.exe");

            if (!File.Exists(initDbExe))
                throw new InvalidOperationException($"PostgreSQL 18 binaries not found at '{PgBinDir}'. Set MHE_TEST_POSTGRES_CONNECTION.");

            await RunProcessAsync(initDbExe, $"-D \"{_tempDataDir}\" -U postgres -A trust --encoding=UTF8 --locale=C", redirectOutput: true);
            await RunProcessAsync(pgCtlExe, $"-D \"{_tempDataDir}\" -l \"{_tempDataDir}\\postgres.log\" -o \"-p {_port} -h 127.0.0.1\" -w start", redirectOutput: false);
            _ownsCluster = true;

            await RunProcessAsync(createdbExe, $"-h 127.0.0.1 -p {_port} -U postgres mhe_test", redirectOutput: true);
            ConnectionString = $"Host=127.0.0.1;Port={_port};Database=mhe_test;Username=postgres;Include Error Detail=true";
        }

        // Apply actual EF Core migrations to the fresh PostgreSQL 18 database
        var opts = new DbContextOptionsBuilder<MheDbContext>()
            .UseNpgsql(ConnectionString, npgsql => npgsql.MigrationsAssembly(typeof(MheDbContext).Assembly.FullName))
            .Options;

        await using var db = new MheDbContext(opts);
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_ownsCluster && _tempDataDir is not null)
        {
            try
            {
                var pgCtlExe = Path.Combine(PgBinDir, "pg_ctl.exe");
                await RunProcessAsync(pgCtlExe, $"-D \"{_tempDataDir}\" -m immediate -w stop", redirectOutput: false, ignoreFailure: true);
            }
            catch
            {
                // Ignore cleanup shutdown errors
            }

            try
            {
                if (Directory.Exists(_tempDataDir))
                    Directory.Delete(_tempDataDir, recursive: true);
            }
            catch
            {
                // Ignore Windows file-handle lingering delay
            }
        }
    }

    public MheApiFactory CreateApiFactory(
        bool enableWorkers = false,
        IReadOnlyDictionary<string, string?>? extraConfig = null) =>
        new(ConnectionString, enableWorkers, extraConfig);

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task RunProcessAsync(string fileName, string arguments, bool redirectOutput = true, bool ignoreFailure = false)
    {
        var psi = new ProcessStartInfo(fileName, arguments)
        {
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}");
        var stdout = redirectOutput ? await proc.StandardOutput.ReadToEndAsync() : string.Empty;
        var stderr = redirectOutput ? await proc.StandardError.ReadToEndAsync() : string.Empty;
        await proc.WaitForExitAsync();

        if (!ignoreFailure && proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"Command '{fileName} {arguments}' failed (exit {proc.ExitCode}): {stdout}\n{stderr}");
        }
    }
}

public sealed class MheApiFactory : WebApplicationFactory<Program>
{
    private readonly string _connectionString;
    private readonly bool _enableWorkers;
    private readonly IReadOnlyDictionary<string, string?>? _extraConfig;

    public MheApiFactory(
        string connectionString,
        bool enableWorkers = false,
        IReadOnlyDictionary<string, string?>? extraConfig = null)
    {
        _connectionString = connectionString;
        _enableWorkers = enableWorkers;
        _extraConfig = extraConfig;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = _connectionString,
            ["Database:SeedDefaultCatalogOnStartup"] = "false",
            ["ContextAuth:RequireAuthentication"] = "true",
            ["Dispatch:UnlimitedSearchUntilAccepted"] = "false",
            ["ContextAuth:SigningKey"] = PostgresTestClusterFixture.SigningKey,
            ["ContextAuth:AdminBootstrapKey"] = PostgresTestClusterFixture.AdminBootstrapKey,
            ["Redis:Enabled"] = "false",
            ["Swagger:Enabled"] = "true",
            ["DisableBackgroundWorkers"] = (!_enableWorkers).ToString()
        };
        if (_extraConfig is not null)
        {
            foreach (var kv in _extraConfig) settings[kv.Key] = kv.Value;
        }
        foreach (var kv in settings)
        {
            builder.UseSetting(kv.Key, kv.Value);
        }
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(settings));
    }

    public HttpClient CreateAdminClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Bootstrap-Key", PostgresTestClusterFixture.AdminBootstrapKey);
        return client;
    }

    public HttpClient CreateContextClient(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task WithDbAsync(Func<MheDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
        await action(db);
    }
}

[CollectionDefinition("PostgresCluster")]
public sealed class PostgresClusterCollection : ICollectionFixture<PostgresTestClusterFixture>;
