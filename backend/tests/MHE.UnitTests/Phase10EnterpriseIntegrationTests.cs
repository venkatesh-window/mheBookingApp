using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure;
using MHE.Infrastructure.Integrations;
using MHE.Infrastructure.Integrations.Sandbox;

namespace MHE.UnitTests;

public sealed class Phase10EnterpriseIntegrationTests
{
    private sealed class FakeClock : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    }

    private sealed class NoOpAudit : IAuditLogger
    {
        public List<string> Actions { get; } = new();

        public Task LogAsync(Guid factoryId, ActorType actorType, string actorId, string action, string entityType, string entityId, string outcome = "SUCCESS", object? metadata = null, string? correlationId = null, CancellationToken ct = default)
        {
            Actions.Add($"{action}:{outcome}");
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryIntegrationRepo : IEnterpriseIntegrationRepository
    {
        public List<IntegrationDeadLetter> DeadLetters { get; } = new();
        public List<NotificationDeliveryLog> NotificationLogs { get; } = new();
        public List<IntegrationSyncRun> SyncRuns { get; } = new();
        public List<IntegrationCheckpoint> Checkpoints { get; } = new();

        public Task<IntegrationSyncRun?> GetSyncRunByIdempotencyAsync(Guid factoryId, IntegrationDomain domain, string idempotencyKey, CancellationToken ct = default)
            => Task.FromResult(SyncRuns.FirstOrDefault(r => r.FactoryId == factoryId && r.Domain == domain && r.IdempotencyKey == idempotencyKey));

        public Task AddSyncRunAsync(IntegrationSyncRun run, CancellationToken ct = default) { SyncRuns.Add(run); return Task.CompletedTask; }
        public Task<IReadOnlyList<IntegrationSyncRun>> ListSyncRunsAsync(Guid factoryId, IntegrationDomain? domain, int take, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IntegrationSyncRun>>(SyncRuns);
        public Task<IntegrationCheckpoint?> GetCheckpointAsync(Guid factoryId, IntegrationDomain domain, CancellationToken ct = default) => Task.FromResult(Checkpoints.FirstOrDefault(c => c.FactoryId == factoryId && c.Domain == domain));
        public Task UpsertCheckpointAsync(Guid factoryId, IntegrationDomain domain, string providerName, DateTimeOffset syncTimestampUtc, string? cursor, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddDeadLetterAsync(IntegrationDeadLetter deadLetter, CancellationToken ct = default) { DeadLetters.Add(deadLetter); return Task.CompletedTask; }
        public Task<IntegrationDeadLetter?> GetDeadLetterAsync(Guid deadLetterId, CancellationToken ct = default) => Task.FromResult(DeadLetters.FirstOrDefault(d => d.Id == deadLetterId));
        public Task<IReadOnlyList<IntegrationDeadLetter>> ListDeadLettersAsync(Guid? factoryId, DeadLetterStatus? status, int take, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<IntegrationDeadLetter>>(DeadLetters);
        public Task<int> CountPendingDeadLettersAsync(Guid factoryId, IntegrationDomain? domain = null, CancellationToken ct = default) => Task.FromResult(DeadLetters.Count(d => d.Status == DeadLetterStatus.PendingRetry));
        public Task<IReadOnlyList<ExternalIdentityMapping>> ListIdentityMappingsAsync(Guid factoryId, int take, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ExternalIdentityMapping>>(Array.Empty<ExternalIdentityMapping>());
        public Task<bool> HasNotificationDeliveryAsync(Guid factoryId, string idempotencyKey, NotificationChannelType channel, CancellationToken ct = default)
            => Task.FromResult(NotificationLogs.Any(n => n.FactoryId == factoryId && n.IdempotencyKey == idempotencyKey && n.Channel == channel));
        public Task AddNotificationDeliveryLogAsync(NotificationDeliveryLog log, CancellationToken ct = default) { NotificationLogs.Add(log); return Task.CompletedTask; }
        public Task<IReadOnlyList<NotificationDeliveryLog>> ListNotificationDeliveryLogsAsync(Guid factoryId, int take, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<NotificationDeliveryLog>>(NotificationLogs);
        public Task SaveChangesAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class StubHostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "MHE.UnitTests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class StubNotificationChannel(
        NotificationChannelType channelType,
        Func<NotificationDispatchRequest, CancellationToken, Task> onSend) : INotificationDeliveryChannel
    {
        public NotificationChannelType ChannelType => channelType;
        public EnterpriseProviderMode Mode => EnterpriseProviderMode.HttpRest;
        public string ProviderName => $"TEST_{channelType}";
        public bool IsEnabled => true;
        public Task SendAsync(NotificationChannelType channel, string recipient, string subject, string body, NotificationDispatchRequest request, CancellationToken ct = default)
            => onSend(request, ct);
    }

    [Fact]
    public async Task ResilienceExecutor_RetriesTransientFailures_OpensCircuit_AndQueuesDeadLetters()
    {
        var clock = new FakeClock();
        var repo = new InMemoryIntegrationRepo();
        var circuits = new InMemoryCircuitBreakerRegistry();
        var executor = new IntegrationResilienceExecutor(circuits, repo, clock, NullLogger<IntegrationResilienceExecutor>.Instance);
        var policy = new ResilientExecutionPolicy(IntegrationDomain.Maintenance, TimeoutSeconds: 2, MaxRetries: 2, InitialBackoffMs: 20, CircuitFailureThreshold: 2, CircuitOpenSeconds: 30);

        var attempts = 0;
        var resOk = await executor.ExecuteAsync(
            Guid.NewGuid(),
            policy,
            "SYNC_TEST",
            "idemp-1",
            "corr-1",
            new { a = 1 },
            _ =>
            {
                attempts++;
                if (attempts < 3)
                    throw new HttpRequestException("Transient 503", null, HttpStatusCode.ServiceUnavailable);
                return Task.FromResult("RECOVERED");
            });

        Assert.True(resOk.Succeeded);
        Assert.Equal(3, resOk.AttemptsUsed);
        Assert.Equal("RECOVERED", resOk.Value);
        Assert.Empty(repo.DeadLetters);

        // Two terminal failures open the circuit breaker
        for (var i = 0; i < 2; i++)
        {
            var fail = await executor.ExecuteAsync<string>(
                Guid.NewGuid(), policy, "SYNC_FAIL", $"fail-{i}", "corr", new { i },
                _ => throw new HttpRequestException("Upstream down", null, HttpStatusCode.BadGateway));
            Assert.False(fail.Succeeded);
            Assert.True(fail.DeadLettered);
        }

        Assert.Equal("OPEN", circuits.GetState(IntegrationDomain.Maintenance, clock.UtcNow).State);

        // Next call while OPEN short-circuits immediately without hitting upstream delegate
        var upstreamInvokedWhileOpen = false;
        var openRes = await executor.ExecuteAsync<string>(
            Guid.NewGuid(), policy, "SYNC_SHORTCIRCUIT", "open-1", "corr", new { },
            _ => { upstreamInvokedWhileOpen = true; return Task.FromResult("X"); });

        Assert.False(openRes.Succeeded);
        Assert.Equal("CIRCUIT_OPEN", openRes.ErrorCode);
        Assert.False(upstreamInvokedWhileOpen);
        Assert.Equal(3, repo.DeadLetters.Count);

        // Advance past circuit open window -> half-open -> recovers to CLOSED on success
        clock.UtcNow = clock.UtcNow.AddSeconds(35);
        Assert.Equal("HALF_OPEN", circuits.GetState(IntegrationDomain.Maintenance, clock.UtcNow).State);

        var recovered = await executor.ExecuteAsync(
            Guid.NewGuid(), policy, "SYNC_RECOVER", "rec-1", "corr", null,
            _ => Task.FromResult(42));
        Assert.True(recovered.Succeeded);
        Assert.Equal("CLOSED", circuits.GetState(IntegrationDomain.Maintenance, clock.UtcNow).State);
    }

    [Fact]
    public async Task NotificationDispatcher_IsolatesChannelFailures_AndEnforcesIdempotency()
    {
        var clock = new FakeClock();
        var repo = new InMemoryIntegrationRepo();
        var circuits = new InMemoryCircuitBreakerRegistry();
        var executor = new IntegrationResilienceExecutor(circuits, repo, clock, NullLogger<IntegrationResilienceExecutor>.Instance);
        var audit = new NoOpAudit();

        var emailCalls = 0;
        var smsCalls = 0;
        var channels = new INotificationDeliveryChannel[]
        {
            new StubNotificationChannel(NotificationChannelType.Email, (_, _) => { emailCalls++; return Task.CompletedTask; }),
            new StubNotificationChannel(NotificationChannelType.Sms, (_, _) => { smsCalls++; throw new HttpRequestException("SMS Gateway Offline"); })
        };

        var options = new EnterpriseIntegrationsOptions
        {
            Notifications = new NotificationIntegrationOptions
            {
                Mode = EnterpriseProviderMode.HttpRest,
                ProviderName = "TEST_GATEWAY",
                EmailEnabled = true,
                SmsEnabled = true,
                MaxRetries = 0,
                InitialBackoffMs = 20,
                CircuitFailureThreshold = 10
            }
        };

        var dispatcher = new NotificationDispatchService(channels, repo, executor, options, clock, audit, NullLogger<NotificationDispatchService>.Instance);
        var factoryId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();

        await dispatcher.DispatchEventAsync(
            factoryId,
            bookingId,
            "BOOKING_CREATED",
            "CAT-20261208-AAA111",
            new Dictionary<string, string> { ["station"] = "BAY-4", ["mheType"] = "Forklift 5T" },
            "notif-key-1");

        // Second dispatch with identical idempotency key does NOT re-send
        await dispatcher.DispatchEventAsync(
            factoryId,
            bookingId,
            "BOOKING_CREATED",
            "CAT-20261208-AAA111",
            new Dictionary<string, string> { ["station"] = "BAY-4", ["mheType"] = "Forklift 5T" },
            "notif-key-1");

        Assert.Equal(1, emailCalls);
        Assert.Equal(1, smsCalls);
        Assert.Equal(2, repo.NotificationLogs.Count);
        Assert.Contains(repo.NotificationLogs, l => l.Channel == NotificationChannelType.Email && l.Status == "SENT");
        Assert.Contains(repo.NotificationLogs, l => l.Channel == NotificationChannelType.Sms && l.Status == "DEAD_LETTERED");
        Assert.Single(repo.DeadLetters);
    }

    [Fact]
    public async Task HttpAdapters_DeserializesRealHttpPayload_AndRejectsMissingBaseUrl()
    {
        var opts = new EnterpriseIntegrationsOptions
        {
            EmployeeDirectory = new IntegrationEndpointOptions
            {
                Mode = EnterpriseProviderMode.HttpRest,
                ProviderName = "CAT_HR_API",
                BaseUrl = "https://hr.internal.example",
                EndpointPath = "/v1/employees",
                ApiKey = "secret-key"
            }
        };

        string? observedHeader = null;
        var http = new HttpClient(new DelegateHandler((req, _) =>
        {
            observedHeader = req.Headers.GetValues("X-Api-Key").FirstOrDefault();
            var json = "[{\"externalSubject\":\"emp-99\",\"factoryCode\":\"CAT_P8\",\"displayName\":\"Jane Operator\",\"email\":\"jane@example.com\",\"roleCode\":\"CAT_DISPATCH_OPERATOR\",\"departmentCode\":\"LOG\",\"badgeNumber\":\"B-99\",\"isActive\":true,\"updatedAtUtc\":\"2026-12-08T10:00:00Z\"}]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }));

        var adapter = new HttpEmployeeDirectoryAdapter(http, Options.Create(opts));
        var rows = await adapter.FetchEmployeesAsync("CAT_P8", null);

        Assert.Single(rows);
        Assert.Equal("emp-99", rows[0].ExternalSubject);
        Assert.Equal("secret-key", observedHeader);

        opts.EmployeeDirectory.BaseUrl = string.Empty;
        await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.FetchEmployeesAsync("CAT_P8", null));
    }

    [Fact]
    public async Task ProductionGuard_BlocksSandboxAdapters_AndTestSigningKeys_InProduction()
    {
        var prodEnv = new StubHostEnvironment("Production");
        var options = Options.Create(new EnterpriseIntegrationsOptions());

        Assert.Throws<InvalidOperationException>(() => new SandboxEmployeeDirectoryAdapter(options, prodEnv));
        Assert.Throws<InvalidOperationException>(() => new SandboxMaintenanceSystemAdapter(options, prodEnv));

        var validator = new ProductionSafetyValidatorHostedService(
            prodEnv,
            new EnterpriseAuthOptions { AllowHs256TestKey = true },
            new EnterpriseIntegrationsOptions());

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }
}
