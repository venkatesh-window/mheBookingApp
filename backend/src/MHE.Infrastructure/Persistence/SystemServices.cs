using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using MHE.Application.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Persistence;

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class DispatchWakeupSignal : IDispatchWakeupSignal
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });

    public ValueTask NotifyBookingQueuedAsync(Guid bookingId, CancellationToken ct = default) =>
        _channel.Writer.WriteAsync(bookingId, ct);

    public IAsyncEnumerable<Guid> ReadQueuedBookingsAsync(CancellationToken ct = default) =>
        _channel.Reader.ReadAllAsync(ct);
}

public sealed class AuditLogger : IAuditLogger
{
    private readonly MheDbContext _db;
    private readonly IClock _clock;

    public AuditLogger(MheDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task LogAsync(
        Guid factoryId,
        ActorType actorType,
        string actorId,
        string action,
        string entityType,
        string entityId,
        string outcome = "SUCCESS",
        object? metadata = null,
        string? correlationId = null,
        CancellationToken ct = default)
    {
        if (factoryId == Guid.Empty) return;

        var entry = new AuditLog
        {
            FactoryId = factoryId,
            ActorType = actorType,
            ActorId = string.IsNullOrWhiteSpace(actorId) ? "SYSTEM" : actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Outcome = outcome,
            MetadataJson = metadata is null ? null : JsonSerializer.Serialize(metadata),
            CorrelationId = correlationId,
            OccurredAt = _clock.UtcNow
        };

        _db.AuditLogs.Add(entry);
        await _db.SaveChangesAsync(ct);
    }
}

public sealed class IdempotencyService : IIdempotencyService
{
    private readonly MheDbContext _db;
    private readonly IClock _clock;

    public IdempotencyService(MheDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<(bool Replayed, int StatusCode, string ResponseJson)> TryGetExistingAsync(
        Guid factoryId,
        string operationName,
        string idempotencyKey,
        string requestHash,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var existing = await _db.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.FactoryId == factoryId
                && x.OperationName == operationName
                && x.IdempotencyKey == idempotencyKey
                && x.ExpiresAt > now, ct);

        if (existing is null) return (false, 0, string.Empty);

        if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
        {
            throw new AppDomainException(
                "IDEMPOTENCY_KEY_CONFLICT",
                "Idempotency-Key was reused with a different request payload.",
                409);
        }

        return (true, existing.ResponseStatusCode, existing.ResponseBodyJson);
    }

    public async Task SaveResultAsync(
        Guid factoryId,
        string operationName,
        string idempotencyKey,
        string requestHash,
        int statusCode,
        object responseBody,
        TimeSpan ttl,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var record = new IdempotencyRecord
        {
            FactoryId = factoryId,
            IdempotencyKey = idempotencyKey,
            OperationName = operationName,
            RequestHash = requestHash,
            ResponseStatusCode = statusCode,
            ResponseBodyJson = JsonSerializer.Serialize(responseBody, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            CreatedAt = now,
            ExpiresAt = now.Add(ttl)
        };

        _db.IdempotencyRecords.Add(record);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            _db.Entry(record).State = EntityState.Detached;
        }
    }

    public static string HashPayload(string rawBody) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody ?? string.Empty)));
}

public interface IPostGisCapabilityProbe
{
    Task<bool> IsPostGisAvailableAsync(MheDbContext db, CancellationToken ct = default);
}

public sealed class PostGisCapabilityProbe : IPostGisCapabilityProbe
{
    private volatile bool _checked;
    private volatile bool _available;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<bool> IsPostGisAvailableAsync(MheDbContext db, CancellationToken ct = default)
    {
        if (_checked) return _available;

        await _lock.WaitAsync(ct);
        try
        {
            if (_checked) return _available;

            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'postgis');";
            if (cmd.Connection!.State != System.Data.ConnectionState.Open)
                await cmd.Connection.OpenAsync(ct);

            var result = await cmd.ExecuteScalarAsync(ct);
            _available = result is true;
            _checked = true;
            return _available;
        }
        catch
        {
            _available = false;
            _checked = true;
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }
}
