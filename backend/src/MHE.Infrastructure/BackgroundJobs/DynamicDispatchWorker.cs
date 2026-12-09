using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MHE.Application.Common;
using MHE.Application.Modules.Dispatch;

namespace MHE.Infrastructure.BackgroundJobs;

public sealed class DispatchWorkerHeartbeat
{
    private long _lastTickUnixMs;
    private int _isEnabled;

    public bool IsWorkerEnabled => Volatile.Read(ref _isEnabled) == 1;

    public DateTimeOffset? LastTickUtc
    {
        get
        {
            var ms = Interlocked.Read(ref _lastTickUnixMs);
            return ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        }
    }

    public void MarkEnabled() => Volatile.Write(ref _isEnabled, 1);

    public void RecordTick(DateTimeOffset utcNow) =>
        Interlocked.Exchange(ref _lastTickUnixMs, utcNow.ToUnixTimeMilliseconds());
}

public sealed class DynamicDispatchWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDispatchWakeupSignal _wakeup;
    private readonly DispatchWorkerHeartbeat _heartbeat;
    private readonly ILogger<DynamicDispatchWorker> _logger;

    public DynamicDispatchWorker(
        IServiceScopeFactory scopeFactory,
        IDispatchWakeupSignal wakeup,
        DispatchWorkerHeartbeat heartbeat,
        ILogger<DynamicDispatchWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _wakeup = wakeup;
        _heartbeat = heartbeat;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _heartbeat.MarkEnabled();
        _heartbeat.RecordTick(DateTimeOffset.UtcNow);
        _logger.LogInformation("DynamicDispatchWorker started. Running 1s periodic tick + immediate booking wakeup channel.");

        var wakeupTask = ProcessImmediateWakeupsAsync(stoppingToken);
        var timerTask = ProcessPeriodicExpansionsAsync(stoppingToken);

        await Task.WhenAll(wakeupTask, timerTask);
    }

    private async Task ProcessImmediateWakeupsAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var bookingId in _wakeup.ReadQueuedBookingsAsync(stoppingToken))
            {
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
                    await engine.ProcessImmediateSweepAsync(bookingId, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error executing immediate T=0s dispatch sweep for booking {BookingId}.", bookingId);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected shutdown
        }
    }

    private async Task ProcessPeriodicExpansionsAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                _heartbeat.RecordTick(DateTimeOffset.UtcNow);
                try
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();

                    var released = await engine.ProcessScheduledReleasesAsync(stoppingToken);
                    if (released > 0)
                    {
                        _logger.LogInformation("Released {Count} scheduled bookings into SEARCHING_FOR_DRIVER.", released);
                    }

                    await engine.ProcessDueExpansionsAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error during DynamicDispatchWorker periodic expansion tick.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Expected shutdown
        }
    }
}
