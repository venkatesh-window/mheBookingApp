using System.Text.Json;
using Microsoft.Extensions.Logging;
using MHE.Application.Common;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Factories;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Integrations;

public sealed class EnterpriseSyncOrchestrator
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly EnterpriseIntegrationsOptions _options;
    private readonly IEmployeeDirectoryAdapter _employeeAdapter;
    private readonly IDriverRosterAdapter _driverAdapter;
    private readonly IMheInventoryAdapter _mheAdapter;
    private readonly IMaintenanceSystemAdapter _maintenanceAdapter;
    private readonly IEnterpriseSyncApplier _applier;
    private readonly IEnterpriseIntegrationRepository _repo;
    private readonly IFactoryRepository _factories;
    private readonly ICircuitBreakerRegistry _circuits;
    private readonly IntegrationResilienceExecutor _executor;
    private readonly AdminAccessGuard _guard;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly ILogger<EnterpriseSyncOrchestrator> _logger;

    public EnterpriseSyncOrchestrator(
        EnterpriseIntegrationsOptions options,
        IEmployeeDirectoryAdapter employeeAdapter,
        IDriverRosterAdapter driverAdapter,
        IMheInventoryAdapter mheAdapter,
        IMaintenanceSystemAdapter maintenanceAdapter,
        IEnterpriseSyncApplier applier,
        IEnterpriseIntegrationRepository repo,
        IFactoryRepository factories,
        ICircuitBreakerRegistry circuits,
        IntegrationResilienceExecutor executor,
        AdminAccessGuard guard,
        ICurrentFactoryContext context,
        IClock clock,
        IAuditLogger audit,
        ILogger<EnterpriseSyncOrchestrator> logger)
    {
        _options = options;
        _employeeAdapter = employeeAdapter;
        _driverAdapter = driverAdapter;
        _mheAdapter = mheAdapter;
        _maintenanceAdapter = maintenanceAdapter;
        _applier = applier;
        _repo = repo;
        _factories = factories;
        _circuits = circuits;
        _executor = executor;
        _guard = guard;
        _context = context;
        _clock = clock;
        _audit = audit;
        _logger = logger;
    }

    public async Task<EnterpriseIntegrationsOverviewDto> GetOverviewAsync(
        Guid? requestedFactoryId,
        string environmentName,
        EnterpriseAuthStatusDto authStatus,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "VIEW_ENTERPRISE_INTEGRATIONS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager, AdminRole.DispatchOperator, AdminRole.ReadOnlyAuditor);

        var now = _clock.UtcNow;
        var domains = new List<IntegrationDomainStatusDto>();
        var totalDeadLetters = 0;

        foreach (var domain in new[]
        {
            IntegrationDomain.EmployeeDirectory,
            IntegrationDomain.DriverRoster,
            IntegrationDomain.MheInventory,
            IntegrationDomain.Maintenance,
            IntegrationDomain.Notifications
        })
        {
            var (mode, providerName, configured) = DescribeEndpoint(domain);
            var circuit = _circuits.GetState(domain, now);
            var checkpoint = await _repo.GetCheckpointAsync(factoryId, domain, ct);
            var recent = await _repo.ListSyncRunsAsync(factoryId, domain, 1, ct);
            var pendingDeadLetters = await _repo.CountPendingDeadLettersAsync(factoryId, domain, ct);
            totalDeadLetters += pendingDeadLetters;

            var lastRun = recent.FirstOrDefault();
            domains.Add(new IntegrationDomainStatusDto(
                domain.ToSnakeUpper(),
                mode.ToSnakeUpper(),
                providerName,
                configured,
                circuit.State,
                circuit.ConsecutiveFailures,
                circuit.OpenedUntilUtc,
                checkpoint?.LastSuccessfulSyncAt,
                lastRun?.Status.ToSnakeUpper(),
                lastRun?.StartedAt,
                pendingDeadLetters));
        }

        return new EnterpriseIntegrationsOverviewDto(environmentName, authStatus, domains, totalDeadLetters);
    }

    public async Task<IntegrationSyncRunDto> RunSyncAsync(
        Guid? requestedFactoryId,
        string domainText,
        TriggerIntegrationSyncRequestDto request,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "RUN_ENTERPRISE_SYNC",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager, AdminRole.DispatchOperator);

        if (!EnumFormatExtensions.TryParseSnake<IntegrationDomain>(domainText, out var domain)
            || domain is IntegrationDomain.Identity or IntegrationDomain.Notifications)
        {
            throw new AppDomainException("INVALID_INTEGRATION_DOMAIN", $"Unsupported sync domain '{domainText}'.", 400);
        }

        var syncMode = IntegrationSyncMode.Incremental;
        if (!string.IsNullOrWhiteSpace(request.SyncMode))
        {
            if (!EnumFormatExtensions.TryParseSnake<IntegrationSyncMode>(request.SyncMode, out syncMode))
                throw new AppDomainException("INVALID_SYNC_MODE", $"Invalid sync mode '{request.SyncMode}'.", 400);
        }

        var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? $"manual:{domain.ToSnakeUpper()}:{Guid.NewGuid():N}"
            : request.IdempotencyKey.Trim();

        var existingRun = await _repo.GetSyncRunByIdempotencyAsync(factoryId, domain, idempotencyKey, ct);
        if (existingRun is not null)
        {
            return ToDto(existingRun);
        }

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Target factory does not exist.", 404);

        var (mode, providerName, _) = DescribeEndpoint(domain);
        var corr = Guid.NewGuid().ToString("N")[..16];
        var now = _clock.UtcNow;
        var checkpoint = await _repo.GetCheckpointAsync(factoryId, domain, ct);
        DateTimeOffset? watermarkBefore = syncMode == IntegrationSyncMode.Full ? null : checkpoint?.LastSuccessfulSyncAt;
        var triggeredBy = _context.DeviceOrStationCode ?? _context.AdminRole?.ToSnakeUpper() ?? "FACTORY_ADMIN";

        if (mode == EnterpriseProviderMode.Disabled)
        {
            var disabledRun = new IntegrationSyncRun
            {
                FactoryId = factoryId,
                Domain = domain,
                ProviderName = providerName,
                ProviderMode = mode,
                SyncMode = syncMode,
                Status = IntegrationSyncStatus.SkippedDisabled,
                CorrelationId = corr,
                IdempotencyKey = idempotencyKey,
                WatermarkBeforeUtc = watermarkBefore,
                ErrorMessage = $"Integration endpoint for {domain.ToSnakeUpper()} is configured as DISABLED.",
                TriggeredBy = triggeredBy,
                StartedAt = now,
                CompletedAt = now
            };
            await _repo.AddSyncRunAsync(disabledRun, ct);
            await _repo.SaveChangesAsync(ct);
            return ToDto(disabledRun);
        }

        var ep = GetEndpointOptions(domain);
        var policy = new ResilientExecutionPolicy(
            domain,
            ep.TimeoutSeconds,
            ep.MaxRetries,
            ep.InitialBackoffMs,
            ep.CircuitFailureThreshold,
            ep.CircuitOpenSeconds);

        var run = new IntegrationSyncRun
        {
            FactoryId = factoryId,
            Domain = domain,
            ProviderName = providerName,
            ProviderMode = mode,
            SyncMode = syncMode,
            Status = IntegrationSyncStatus.Succeeded,
            CorrelationId = corr,
            IdempotencyKey = idempotencyKey,
            WatermarkBeforeUtc = watermarkBefore,
            TriggeredBy = triggeredBy,
            StartedAt = now
        };

        try
        {
            int fetched = 0;
            SyncBatchApplyResult applyResult;

            switch (domain)
            {
                case IntegrationDomain.EmployeeDirectory:
                {
                    var res = await _executor.ExecuteAsync(
                        factoryId, policy, "SYNC_EMPLOYEE_DIRECTORY", idempotencyKey, corr,
                        new { factory.Code, watermarkBefore },
                        token => _employeeAdapter.FetchEmployeesAsync(factory.Code, watermarkBefore, token),
                        ct: ct);
                    if (!res.Succeeded || res.Value is null)
                    {
                        return await PersistFailedRunAsync(run, res.ErrorMessage ?? "Employee sync failed.", factoryId, ct);
                    }
                    fetched = res.Value.Count;
                    applyResult = await _applier.ApplyEmployeesAsync(factoryId, _employeeAdapter.ProviderName, res.Value, ct);
                    break;
                }
                case IntegrationDomain.DriverRoster:
                {
                    var res = await _executor.ExecuteAsync(
                        factoryId, policy, "SYNC_DRIVER_ROSTER", idempotencyKey, corr,
                        new { factory.Code, watermarkBefore },
                        token => _driverAdapter.FetchDriversAsync(factory.Code, watermarkBefore, token),
                        ct: ct);
                    if (!res.Succeeded || res.Value is null)
                    {
                        return await PersistFailedRunAsync(run, res.ErrorMessage ?? "Driver sync failed.", factoryId, ct);
                    }
                    fetched = res.Value.Count;
                    applyResult = await _applier.ApplyDriversAsync(factoryId, res.Value, ct);
                    break;
                }
                case IntegrationDomain.MheInventory:
                {
                    var res = await _executor.ExecuteAsync(
                        factoryId, policy, "SYNC_MHE_INVENTORY", idempotencyKey, corr,
                        new { factory.Code, watermarkBefore },
                        token => _mheAdapter.FetchAssetsAsync(factory.Code, watermarkBefore, token),
                        ct: ct);
                    if (!res.Succeeded || res.Value is null)
                    {
                        return await PersistFailedRunAsync(run, res.ErrorMessage ?? "MHE inventory sync failed.", factoryId, ct);
                    }
                    fetched = res.Value.Count;
                    applyResult = await _applier.ApplyMheAssetsAsync(factoryId, res.Value, ct);
                    break;
                }
                case IntegrationDomain.Maintenance:
                {
                    var res = await _executor.ExecuteAsync(
                        factoryId, policy, "SYNC_MAINTENANCE", idempotencyKey, corr,
                        new { factory.Code, watermarkBefore },
                        token => _maintenanceAdapter.FetchMaintenanceEventsAsync(factory.Code, watermarkBefore, token),
                        ct: ct);
                    if (!res.Succeeded || res.Value is null)
                    {
                        return await PersistFailedRunAsync(run, res.ErrorMessage ?? "Maintenance sync failed.", factoryId, ct);
                    }
                    fetched = res.Value.Count;
                    applyResult = await _applier.ApplyMaintenanceEventsAsync(factoryId, res.Value, ct);
                    break;
                }
                default:
                    throw new AppDomainException("INVALID_INTEGRATION_DOMAIN", "Unsupported sync domain.", 400);
            }

            var completedAt = _clock.UtcNow;
            run.RecordsFetched = fetched;
            run.RecordsApplied = applyResult.Applied;
            run.RecordsSkippedConflict = applyResult.SkippedConflict;
            run.RecordsFailed = applyResult.Failed;
            run.Status = applyResult.Failed > 0
                ? IntegrationSyncStatus.PartialFailure
                : IntegrationSyncStatus.Succeeded;
            run.WatermarkAfterUtc = completedAt;
            run.SummaryJson = JsonSerializer.Serialize(new { notes = applyResult.Notes }, JsonOpts);
            run.CompletedAt = completedAt;

            await _repo.AddSyncRunAsync(run, ct);
            if (run.Status != IntegrationSyncStatus.Failed)
            {
                await _repo.UpsertCheckpointAsync(factoryId, domain, providerName, completedAt, idempotencyKey, ct);
            }
            await _repo.SaveChangesAsync(ct);

            await _audit.LogAsync(
                factoryId,
                ActorType.FactoryAdmin,
                triggeredBy,
                "ENTERPRISE_SYNC_EXECUTED",
                "IntegrationSyncRun",
                run.Id.ToString(),
                outcome: run.Status == IntegrationSyncStatus.Succeeded ? "SUCCESS" : "PARTIAL_FAILURE",
                metadata: new { domain = domain.ToSnakeUpper(), mode = mode.ToSnakeUpper(), fetched, applyResult.Applied, applyResult.SkippedConflict, applyResult.Failed },
                correlationId: corr,
                ct: ct);

            return ToDto(run);
        }
        catch (Exception ex) when (ex is not AppDomainException)
        {
            _logger.LogError(ex, "Unexpected failure during enterprise sync {Domain} for factory {FactoryId}.", domain, factoryId);
            return await PersistFailedRunAsync(run, ex.Message, factoryId, ct);
        }
    }

    public async Task<IReadOnlyList<IntegrationSyncRunDto>> ListSyncRunsAsync(
        Guid? requestedFactoryId,
        string? domainText,
        int take = 30,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "LIST_SYNC_RUNS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager, AdminRole.DispatchOperator, AdminRole.ReadOnlyAuditor);

        IntegrationDomain? domain = null;
        if (!string.IsNullOrWhiteSpace(domainText) && EnumFormatExtensions.TryParseSnake<IntegrationDomain>(domainText, out var parsed))
        {
            domain = parsed;
        }

        var rows = await _repo.ListSyncRunsAsync(factoryId, domain, Math.Clamp(take, 1, 100), ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<IntegrationDeadLetterDto>> ListDeadLettersAsync(
        Guid? requestedFactoryId,
        string? statusText,
        int take = 50,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "LIST_DEAD_LETTERS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.FleetManager, AdminRole.DispatchOperator, AdminRole.ReadOnlyAuditor);

        DeadLetterStatus? status = null;
        if (!string.IsNullOrWhiteSpace(statusText) && EnumFormatExtensions.TryParseSnake<DeadLetterStatus>(statusText, out var parsed))
        {
            status = parsed;
        }

        var rows = await _repo.ListDeadLettersAsync(factoryId, status, Math.Clamp(take, 1, 100), ct);
        return rows.Select(ToDeadLetterDto).ToList();
    }

    public async Task<IntegrationDeadLetterDto> RetryDeadLetterAsync(
        Guid? requestedFactoryId,
        Guid deadLetterId,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "RETRY_DEAD_LETTER",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        var dl = await _repo.GetDeadLetterAsync(deadLetterId, ct)
            ?? throw new AppDomainException("DEAD_LETTER_NOT_FOUND", "Dead letter item not found.", 404);

        if (dl.FactoryId.HasValue && dl.FactoryId.Value != factoryId)
            throw new AppDomainException("CROSS_FACTORY_ACCESS_DENIED", "Dead letter belongs to another factory.", 403);

        var now = _clock.UtcNow;
        dl.AttemptCount++;
        dl.LastAttemptAt = now;

        if (dl.Domain is IntegrationDomain.EmployeeDirectory or IntegrationDomain.DriverRoster or IntegrationDomain.MheInventory or IntegrationDomain.Maintenance)
        {
            var replayRun = await RunSyncAsync(
                factoryId,
                dl.Domain.ToSnakeUpper(),
                new TriggerIntegrationSyncRequestDto("INCREMENTAL", $"dlq-retry:{dl.Id:N}:{dl.AttemptCount}"),
                ct);

            if (replayRun.Status is "SUCCEEDED" or "PARTIAL_FAILURE")
            {
                dl.Status = DeadLetterStatus.RetriedSucceeded;
                dl.ResolvedAt = now;
                dl.NextRetryAt = null;
            }
            else
            {
                dl.Status = dl.AttemptCount >= dl.MaxRetries ? DeadLetterStatus.Exhausted : DeadLetterStatus.PendingRetry;
                dl.ErrorMessage = replayRun.ErrorMessage ?? dl.ErrorMessage;
                dl.NextRetryAt = dl.Status == DeadLetterStatus.PendingRetry ? now.AddMinutes(10) : null;
            }
        }
        else
        {
            dl.Status = dl.AttemptCount >= dl.MaxRetries ? DeadLetterStatus.Exhausted : DeadLetterStatus.RetriedSucceeded;
            dl.ResolvedAt = dl.Status == DeadLetterStatus.RetriedSucceeded ? now : null;
        }

        await _repo.SaveChangesAsync(ct);

        var actorId = _context.DeviceOrStationCode ?? _context.AdminRole?.ToSnakeUpper() ?? "FACTORY_ADMIN";
        await _audit.LogAsync(
            factoryId,
            ActorType.FactoryAdmin,
            actorId,
            "DEAD_LETTER_RETRIED",
            "IntegrationDeadLetter",
            dl.Id.ToString(),
            outcome: dl.Status.ToSnakeUpper(),
            metadata: new { domain = dl.Domain.ToSnakeUpper(), dl.AttemptCount, status = dl.Status.ToSnakeUpper() },
            ct: ct);

        return ToDeadLetterDto(dl);
    }

    public async Task<IReadOnlyList<NotificationDeliveryLogDto>> ListNotificationLogsAsync(
        Guid? requestedFactoryId,
        int take = 50,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "LIST_NOTIFICATION_DELIVERY_LOGS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.ReadOnlyAuditor);

        var rows = await _repo.ListNotificationDeliveryLogsAsync(factoryId, Math.Clamp(take, 1, 100), ct);
        return rows.Select(n => new NotificationDeliveryLogDto(
            n.Id,
            n.FactoryId,
            n.BookingId,
            n.Channel.ToSnakeUpper(),
            n.ProviderName,
            n.TemplateKey,
            n.RecipientAddress,
            n.Subject,
            n.BodyPreview,
            n.IdempotencyKey,
            n.Status,
            n.AttemptCount,
            n.ErrorMessage,
            n.CreatedAt,
            n.DeliveredAt)).ToList();
    }

    public async Task<IReadOnlyList<ExternalIdentityMappingDto>> ListIdentityMappingsAsync(
        Guid? requestedFactoryId,
        int take = 50,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "LIST_IDENTITY_MAPPINGS",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.ReadOnlyAuditor);

        var rows = await _repo.ListIdentityMappingsAsync(factoryId, Math.Clamp(take, 1, 100), ct);
        return rows.Select(m => new ExternalIdentityMappingDto(
            m.Id,
            m.FactoryId,
            m.ProviderName,
            m.ExternalSubject,
            m.ExternalEmail,
            m.DisplayName,
            m.ExternalRole,
            m.MappedContextType.ToSnakeUpper(),
            m.MappedAdminRole?.ToSnakeUpper(),
            m.MappedDriverId,
            m.DepartmentCode,
            m.IsActive,
            m.LastAuthenticatedAt,
            m.UpdatedAt)).ToList();
    }

    private async Task<IntegrationSyncRunDto> PersistFailedRunAsync(
        IntegrationSyncRun run,
        string errorMessage,
        Guid factoryId,
        CancellationToken ct)
    {
        run.Status = IntegrationSyncStatus.Failed;
        run.ErrorMessage = errorMessage.Length > 1400 ? errorMessage[..1400] : errorMessage;
        run.CompletedAt = _clock.UtcNow;
        await _repo.AddSyncRunAsync(run, ct);
        await _repo.SaveChangesAsync(ct);

        await _audit.LogAsync(
            factoryId,
            ActorType.FactoryAdmin,
            run.TriggeredBy,
            "ENTERPRISE_SYNC_FAILED",
            "IntegrationSyncRun",
            run.Id.ToString(),
            outcome: "FAILED",
            metadata: new { domain = run.Domain.ToSnakeUpper(), run.ErrorMessage },
            correlationId: run.CorrelationId,
            ct: ct);

        return ToDto(run);
    }

    private IntegrationEndpointOptions GetEndpointOptions(IntegrationDomain domain) => domain switch
    {
        IntegrationDomain.EmployeeDirectory => _options.EmployeeDirectory,
        IntegrationDomain.DriverRoster => _options.DriverRoster,
        IntegrationDomain.MheInventory => _options.MheInventory,
        IntegrationDomain.Maintenance => _options.Maintenance,
        _ => new IntegrationEndpointOptions()
    };

    private (EnterpriseProviderMode Mode, string ProviderName, bool Configured) DescribeEndpoint(IntegrationDomain domain)
    {
        if (domain == IntegrationDomain.Notifications)
        {
            var n = _options.Notifications;
            var cfg = n.Mode == EnterpriseProviderMode.SandboxMock
                || (n.Mode == EnterpriseProviderMode.HttpRest
                    && (!string.IsNullOrWhiteSpace(n.EmailGatewayUrl)
                        || !string.IsNullOrWhiteSpace(n.SmsGatewayUrl)
                        || !string.IsNullOrWhiteSpace(n.WebhookUrl)));
            return (n.Mode, n.ProviderName, cfg);
        }

        var ep = GetEndpointOptions(domain);
        var isCfg = ep.Mode == EnterpriseProviderMode.SandboxMock
            || (ep.Mode == EnterpriseProviderMode.HttpRest && !string.IsNullOrWhiteSpace(ep.BaseUrl));
        return (ep.Mode, ep.ProviderName, isCfg);
    }

    private static IntegrationSyncRunDto ToDto(IntegrationSyncRun r) => new(
        r.Id,
        r.FactoryId,
        r.Domain.ToSnakeUpper(),
        r.ProviderName,
        r.ProviderMode.ToSnakeUpper(),
        r.SyncMode.ToSnakeUpper(),
        r.Status.ToSnakeUpper(),
        r.CorrelationId,
        r.IdempotencyKey,
        r.RecordsFetched,
        r.RecordsApplied,
        r.RecordsSkippedConflict,
        r.RecordsFailed,
        r.WatermarkBeforeUtc,
        r.WatermarkAfterUtc,
        r.ErrorMessage,
        r.TriggeredBy,
        r.StartedAt,
        r.CompletedAt);

    private static IntegrationDeadLetterDto ToDeadLetterDto(IntegrationDeadLetter d) => new(
        d.Id,
        d.FactoryId,
        d.Domain.ToSnakeUpper(),
        d.OperationName,
        d.IdempotencyKey,
        d.CorrelationId,
        d.ErrorCode,
        d.ErrorMessage,
        d.AttemptCount,
        d.MaxRetries,
        d.Status.ToSnakeUpper(),
        d.NextRetryAt,
        d.LastAttemptAt,
        d.ResolvedAt,
        d.CreatedAt);
}
