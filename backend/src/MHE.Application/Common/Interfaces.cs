using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Domain.Routing;

namespace MHE.Application.Common;

public interface ICurrentFactoryContext
{
    bool IsAuthenticated { get; }
    bool HasFactoryScope { get; }
    Guid FactoryId { get; }
    ContextType? ContextType { get; }
    AdminRole? AdminRole { get; }
    Guid? ProvisionedContextId { get; }
    Guid? DriverId { get; }
    string? DeviceOrStationCode { get; }
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed record TokenPayload(
    Guid ProvisionedContextId,
    Guid FactoryId,
    ContextType ContextType,
    Guid? DriverId,
    string DeviceOrStationCode,
    string KeyId,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    AdminRole? AdminRole = null);

public interface IContextTokenService
{
    string IssueSignedToken(TokenPayload payload);
    bool TryValidateSignature(string token, out TokenPayload? payload, out string failureReason);
    string ComputeTokenHash(string rawToken);
}

public interface IAuditLogger
{
    Task LogAsync(
        Guid factoryId,
        ActorType actorType,
        string actorId,
        string action,
        string entityType,
        string entityId,
        string outcome = "SUCCESS",
        object? metadata = null,
        string? correlationId = null,
        CancellationToken ct = default);
}

public interface IIdempotencyService
{
    Task<(bool Replayed, int StatusCode, string ResponseJson)> TryGetExistingAsync(
        Guid factoryId,
        string operationName,
        string idempotencyKey,
        string requestHash,
        CancellationToken ct = default);

    Task SaveResultAsync(
        Guid factoryId,
        string operationName,
        string idempotencyKey,
        string requestHash,
        int statusCode,
        object responseBody,
        TimeSpan ttl,
        CancellationToken ct = default);
}

public interface IDispatchWakeupSignal
{
    ValueTask NotifyBookingQueuedAsync(Guid bookingId, CancellationToken ct = default);
    IAsyncEnumerable<Guid> ReadQueuedBookingsAsync(CancellationToken ct = default);
}

public interface IRoutingService
{
    Task<Result<CalculatedRoute>> CalculateRouteAsync(
        RouteRequest request,
        RouteLegType legType,
        CancellationToken ct = default);
}

public interface IFactoryRoadGraphRepository
{
    Task<RoadGraph> GetFactoryGraphAsync(Guid factoryId, CancellationToken ct = default);
    Task<FactoryRoadEdge?> GetEdgeByIdAsync(Guid factoryId, Guid edgeId, CancellationToken ct = default);
    Task<bool> UpdateEdgeStatusAsync(Guid factoryId, Guid edgeId, RoadStatus status, CancellationToken ct = default);
    void InvalidateCache(Guid factoryId);
}
