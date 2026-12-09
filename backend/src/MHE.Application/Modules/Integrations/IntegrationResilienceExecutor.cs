using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MHE.Application.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Integrations;

public sealed class InMemoryCircuitBreakerRegistry : ICircuitBreakerRegistry
{
    private sealed class CircuitEntry
    {
        public int ConsecutiveFailures { get; set; }
        public DateTimeOffset? OpenedUntilUtc { get; set; }
        public string? LastError { get; set; }
        public object SyncRoot { get; } = new();
    }

    private readonly ConcurrentDictionary<IntegrationDomain, CircuitEntry> _entries = new();

    public bool CanExecute(IntegrationDomain domain, DateTimeOffset utcNow, out DateTimeOffset? openedUntilUtc)
    {
        var entry = _entries.GetOrAdd(domain, _ => new CircuitEntry());
        lock (entry.SyncRoot)
        {
            if (entry.OpenedUntilUtc.HasValue && entry.OpenedUntilUtc.Value > utcNow)
            {
                openedUntilUtc = entry.OpenedUntilUtc;
                return false;
            }

            openedUntilUtc = null;
            return true;
        }
    }

    public void RecordSuccess(IntegrationDomain domain)
    {
        var entry = _entries.GetOrAdd(domain, _ => new CircuitEntry());
        lock (entry.SyncRoot)
        {
            entry.ConsecutiveFailures = 0;
            entry.OpenedUntilUtc = null;
            entry.LastError = null;
        }
    }

    public void RecordFailure(
        IntegrationDomain domain,
        int failureThreshold,
        TimeSpan openDuration,
        DateTimeOffset utcNow,
        string error)
    {
        var entry = _entries.GetOrAdd(domain, _ => new CircuitEntry());
        lock (entry.SyncRoot)
        {
            entry.ConsecutiveFailures++;
            entry.LastError = error.Length > 500 ? error[..500] : error;
            if (entry.ConsecutiveFailures >= Math.Max(1, failureThreshold))
            {
                entry.OpenedUntilUtc = utcNow.Add(openDuration);
            }
        }
    }

    public CircuitStateDto GetState(IntegrationDomain domain, DateTimeOffset utcNow)
    {
        var entry = _entries.GetOrAdd(domain, _ => new CircuitEntry());
        lock (entry.SyncRoot)
        {
            var state = "CLOSED";
            if (entry.OpenedUntilUtc.HasValue)
            {
                state = entry.OpenedUntilUtc.Value > utcNow ? "OPEN" : "HALF_OPEN";
            }

            return new CircuitStateDto(
                domain.ToSnakeUpper(),
                state,
                entry.ConsecutiveFailures,
                entry.OpenedUntilUtc,
                entry.LastError);
        }
    }
}

public sealed record ResilientExecutionPolicy(
    IntegrationDomain Domain,
    int TimeoutSeconds,
    int MaxRetries,
    int InitialBackoffMs,
    int CircuitFailureThreshold,
    int CircuitOpenSeconds);

public sealed record ResilientResult<T>(
    bool Succeeded,
    T? Value,
    string? ErrorCode,
    string? ErrorMessage,
    int AttemptsUsed,
    bool DeadLettered);

public sealed class IntegrationResilienceExecutor
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly ICircuitBreakerRegistry _circuits;
    private readonly IEnterpriseIntegrationRepository _repo;
    private readonly IClock _clock;
    private readonly ILogger<IntegrationResilienceExecutor> _logger;

    public IntegrationResilienceExecutor(
        ICircuitBreakerRegistry circuits,
        IEnterpriseIntegrationRepository repo,
        IClock clock,
        ILogger<IntegrationResilienceExecutor> logger)
    {
        _circuits = circuits;
        _repo = repo;
        _clock = clock;
        _logger = logger;
    }

    public async Task<ResilientResult<T>> ExecuteAsync<T>(
        Guid? factoryId,
        ResilientExecutionPolicy policy,
        string operationName,
        string idempotencyKey,
        string correlationId,
        object? deadLetterPayload,
        Func<CancellationToken, Task<T>> action,
        bool queueDeadLetterOnFailure = true,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        if (!_circuits.CanExecute(policy.Domain, now, out var openedUntil))
        {
            var err = $"Circuit breaker is OPEN until {openedUntil:O} for {policy.Domain.ToSnakeUpper()}.";
            _logger.LogWarning("Skipping integration call {Operation} due to OPEN circuit: {Message}", operationName, err);
            if (queueDeadLetterOnFailure)
            {
                await RecordDeadLetterAsync(
                    factoryId,
                    policy,
                    operationName,
                    idempotencyKey,
                    correlationId,
                    deadLetterPayload,
                    "CIRCUIT_OPEN",
                    err,
                    0,
                    ct);
            }

            return new ResilientResult<T>(false, default, "CIRCUIT_OPEN", err, 0, queueDeadLetterOnFailure);
        }

        var maxAttempts = Math.Max(1, policy.MaxRetries + 1);
        Exception? lastEx = null;
        string lastErrorCode = "INTEGRATION_CALL_FAILED";

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(policy.TimeoutSeconds, 1, 60)));

            try
            {
                var value = await action(timeoutCts.Token);
                _circuits.RecordSuccess(policy.Domain);
                return new ResilientResult<T>(true, value, null, null, attempt, false);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                lastEx = ex;
                lastErrorCode = "TIMEOUT";
                _logger.LogWarning(
                    "Integration call timeout on attempt {Attempt}/{MaxAttempts} for {Operation} ({Domain}).",
                    attempt, maxAttempts, operationName, policy.Domain);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                lastEx = ex;
                lastErrorCode = ex is HttpRequestException httpEx && httpEx.StatusCode.HasValue
                    ? $"HTTP_{(int)httpEx.StatusCode.Value}"
                    : "UPSTREAM_ERROR";
                _logger.LogWarning(
                    ex,
                    "Integration call failure on attempt {Attempt}/{MaxAttempts} for {Operation} ({Domain}).",
                    attempt, maxAttempts, operationName, policy.Domain);
            }

            if (attempt < maxAttempts)
            {
                var delayMs = Math.Min(3000, Math.Max(20, policy.InitialBackoffMs) * (1 << Math.Min(attempt - 1, 4)));
                await Task.Delay(delayMs, ct);
            }
        }

        var errorMessage = lastEx?.Message ?? "Unknown external integration failure.";
        _circuits.RecordFailure(
            policy.Domain,
            policy.CircuitFailureThreshold,
            TimeSpan.FromSeconds(Math.Clamp(policy.CircuitOpenSeconds, 5, 600)),
            _clock.UtcNow,
            errorMessage);

        if (queueDeadLetterOnFailure)
        {
            await RecordDeadLetterAsync(
                factoryId,
                policy,
                operationName,
                idempotencyKey,
                correlationId,
                deadLetterPayload,
                lastErrorCode,
                errorMessage,
                maxAttempts,
                ct);
        }

        return new ResilientResult<T>(false, default, lastErrorCode, errorMessage, maxAttempts, queueDeadLetterOnFailure);
    }

    private async Task RecordDeadLetterAsync(
        Guid? factoryId,
        ResilientExecutionPolicy policy,
        string operationName,
        string idempotencyKey,
        string correlationId,
        object? payload,
        string errorCode,
        string errorMessage,
        int attempts,
        CancellationToken ct)
    {
        var now = _clock.UtcNow;
        var entity = new IntegrationDeadLetter
        {
            FactoryId = factoryId,
            Domain = policy.Domain,
            OperationName = operationName,
            IdempotencyKey = idempotencyKey,
            CorrelationId = correlationId,
            PayloadJson = payload is null ? "{}" : JsonSerializer.Serialize(payload, JsonOpts),
            ErrorCode = errorCode,
            ErrorMessage = errorMessage.Length > 1400 ? errorMessage[..1400] : errorMessage,
            AttemptCount = attempts,
            MaxRetries = Math.Max(1, policy.MaxRetries),
            Status = DeadLetterStatus.PendingRetry,
            NextRetryAt = now.AddMinutes(5),
            LastAttemptAt = now,
            CreatedAt = now
        };

        await _repo.AddDeadLetterAsync(entity, ct);
        await _repo.SaveChangesAsync(ct);
    }
}
