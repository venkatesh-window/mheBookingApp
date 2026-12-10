using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Domain.Entities;

namespace MHE.Application.Modules.Mhe;

public interface IMheRepository
{
    Task<IReadOnlyList<(MheType Type, int TotalOperational, int CurrentlyAvailable)>> GetFactoryCatalogAsync(
        Guid factoryId,
        CancellationToken ct = default);

    Task<MheType?> GetMheTypeAsync(Guid factoryId, Guid mheTypeId, CancellationToken ct = default);

    Task<ScheduledAvailabilityResponseDto> SearchScheduledAvailabilityAsync(
        Guid factoryId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        Guid? mheTypeId,
        decimal? requiredCapacityKg,
        CancellationToken ct = default);
}

public sealed class MheCatalogService
{
    private readonly IMheRepository _mheRepository;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock? _clock;

    public MheCatalogService(IMheRepository mheRepository, ICurrentFactoryContext context, IClock? clock = null)
    {
        _mheRepository = mheRepository;
        _context = context;
        _clock = clock;
    }

    public async Task<IReadOnlyList<MheTypeSummaryDto>> GetFactoryMheTypesAsync(CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var rows = await _mheRepository.GetFactoryCatalogAsync(_context.FactoryId, ct);

        return rows.Select(r => new MheTypeSummaryDto(
                r.Type.Id,
                r.Type.Code,
                r.Type.Name,
                r.Type.Description,
                r.Type.MinCapacityKg,
                r.Type.MaxCapacityKg,
                r.Type.DefaultSpeedMps,
                r.Type.IconKey,
                r.Type.SpecsJson,
                r.TotalOperational,
                r.CurrentlyAvailable))
            .ToList();
    }

    public async Task<ScheduledAvailabilityResponseDto> SearchScheduledAvailabilityAsync(
        DateTimeOffset scheduledStartAt,
        int durationMinutes,
        Guid? mheTypeId = null,
        decimal? requiredCapacityKg = null,
        CancellationToken ct = default)
    {
        if (!_context.HasFactoryScope)
            throw new AppDomainException("UNAUTHORIZED_CONTEXT", "Valid factory context is required.", 401);

        var now = _clock?.UtcNow ?? DateTimeOffset.UtcNow;
        var windowStart = scheduledStartAt.ToUniversalTime();
        if (windowStart <= now.AddMinutes(1))
            throw new AppDomainException("INVALID_SCHEDULED_TIME", "Scheduled start time must be at least 1 minute in the future.", 400);
        if (windowStart > now.AddDays(30))
            throw new AppDomainException("SCHEDULED_TOO_FAR", "Scheduled bookings cannot exceed 30 days ahead.", 400);
        if (durationMinutes is < 5 or > 480)
            throw new AppDomainException("INVALID_DURATION", "Estimated duration must be between 5 and 480 minutes.", 400);

        if (mheTypeId.HasValue && mheTypeId.Value != Guid.Empty)
        {
            var mheType = await _mheRepository.GetMheTypeAsync(_context.FactoryId, mheTypeId.Value, ct)
                ?? throw new AppDomainException("MHE_TYPE_NOT_FOUND", "Selected MHE category does not belong to this factory or is inactive.", 404);

            if (requiredCapacityKg.HasValue && requiredCapacityKg.Value > mheType.MaxCapacityKg)
                throw new AppDomainException("CAPACITY_EXCEEDS_MHE_TYPE", $"Requested capacity {requiredCapacityKg}kg exceeds max {mheType.MaxCapacityKg}kg for {mheType.Name}.", 400);
        }

        var windowEnd = windowStart.AddMinutes(durationMinutes);
        return await _mheRepository.SearchScheduledAvailabilityAsync(
            _context.FactoryId,
            windowStart,
            windowEnd,
            mheTypeId.HasValue && mheTypeId.Value != Guid.Empty ? mheTypeId.Value : null,
            requiredCapacityKg,
            ct);
    }
}
