using Microsoft.Extensions.Diagnostics.HealthChecks;
using MHE.Application.Common;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Enums;
using MHE.Infrastructure.BackgroundJobs;

namespace MHE.API.Middleware;

public sealed class DispatchAndIntegrationHealthCheck : IHealthCheck
{
    private readonly DispatchWorkerHeartbeat _heartbeat;
    private readonly ICircuitBreakerRegistry _circuits;
    private readonly IClock _clock;

    public DispatchAndIntegrationHealthCheck(
        DispatchWorkerHeartbeat heartbeat,
        ICircuitBreakerRegistry circuits,
        IClock clock)
    {
        _heartbeat = heartbeat;
        _circuits = circuits;
        _clock = clock;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var now = _clock.UtcNow;
        var data = new Dictionary<string, object>();

        if (_heartbeat.IsWorkerEnabled)
        {
            var last = _heartbeat.LastTickUtc;
            var ageSec = last.HasValue ? (now - last.Value).TotalSeconds : double.MaxValue;
            data["dispatchWorkerEnabled"] = true;
            data["dispatchWorkerLastTickUtc"] = last?.ToString("O") ?? "NONE";
            data["dispatchWorkerLagSeconds"] = last.HasValue ? Math.Round(ageSec, 2) : -1;

            if (!last.HasValue || ageSec > 30.0)
            {
                return Task.FromResult(HealthCheckResult.Degraded(
                    $"DynamicDispatchWorker heartbeat stale ({ageSec:F1}s).",
                    data: data));
            }
        }
        else
        {
            data["dispatchWorkerEnabled"] = false;
        }

        var openCircuits = new List<string>();
        foreach (var domain in new[]
        {
            IntegrationDomain.EmployeeDirectory,
            IntegrationDomain.DriverRoster,
            IntegrationDomain.MheInventory,
            IntegrationDomain.Maintenance,
            IntegrationDomain.Notifications
        })
        {
            var st = _circuits.GetState(domain, now);
            data[$"circuit:{domain.ToSnakeUpper()}"] = st.State;
            if (st.State == "OPEN")
                openCircuits.Add(domain.ToSnakeUpper());
        }

        if (openCircuits.Count > 0)
        {
            return Task.FromResult(HealthCheckResult.Degraded(
                $"Integration circuit breaker OPEN for: {string.Join(", ", openCircuits)}",
                data: data));
        }

        return Task.FromResult(HealthCheckResult.Healthy("Dispatch worker and integration circuits nominal.", data));
    }
}
