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
}

public sealed class MheCatalogService
{
    private readonly IMheRepository _mheRepository;
    private readonly ICurrentFactoryContext _context;

    public MheCatalogService(IMheRepository mheRepository, ICurrentFactoryContext context)
    {
        _mheRepository = mheRepository;
        _context = context;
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
}
