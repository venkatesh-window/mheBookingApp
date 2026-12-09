using Microsoft.EntityFrameworkCore;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Validation;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class ValidationAndPilotRepository : IFactoryValidationRepository, IPilotFeedbackRepository
{
    private readonly MheDbContext _db;

    public ValidationAndPilotRepository(MheDbContext db) => _db = db;

    public async Task<FactoryValidationSnapshot?> GetFactorySnapshotAsync(Guid factoryId, CancellationToken ct = default)
    {
        var fac = await _db.Factories.IgnoreQueryFilters()
            .Include(f => f.DispatchConfig)
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == factoryId, ct);

        if (fac is null) return null;

        var locs = await _db.FactoryLocations.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.FactoryId == factoryId).ToListAsync(ct);
        var nodes = await _db.FactoryRoadNodes.IgnoreQueryFilters().AsNoTracking()
            .Where(n => n.FactoryId == factoryId).ToListAsync(ct);
        var edges = await _db.FactoryRoadEdges.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.FactoryId == factoryId).ToListAsync(ct);
        var types = await _db.MheTypes.IgnoreQueryFilters().AsNoTracking()
            .Where(m => m.FactoryId == factoryId).ToListAsync(ct);
        var assets = await _db.MheAssets.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId).ToListAsync(ct);
        var assigns = await _db.DriverFactoryAssignments.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId).ToListAsync(ct);
        var quals = await _db.DriverQualifications.IgnoreQueryFilters().AsNoTracking()
            .Where(q => q.FactoryId == factoryId).ToListAsync(ct);
        var avails = await _db.DriverAvailabilities.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.FactoryId == factoryId).ToListAsync(ct);

        return new FactoryValidationSnapshot(
            fac, fac.DispatchConfig, locs, nodes, edges, types, assets, assigns, quals, avails);
    }

    public Task<Booking?> FindBookingByReferenceAsync(Guid factoryId, string bookingReference, CancellationToken ct = default) =>
        _db.Bookings.IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.FactoryId == factoryId && b.BookingReference == bookingReference, ct);

    public async Task AddFeedbackAsync(PilotFeedback entity, CancellationToken ct = default) =>
        await _db.PilotFeedbacks.AddAsync(entity, ct);

    public async Task<IReadOnlyList<PilotFeedback>> ListFeedbackAsync(
        Guid factoryId,
        PilotFeedbackStatus? status,
        PilotFeedbackCategory? category,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var q = _db.PilotFeedbacks.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.FactoryId == factoryId);

        if (status.HasValue) q = q.Where(f => f.Status == status.Value);
        if (category.HasValue) q = q.Where(f => f.Category == category.Value);

        return await q.OrderByDescending(f => f.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);
    }

    public Task<PilotFeedback?> GetFeedbackByIdAsync(Guid factoryId, Guid feedbackId, CancellationToken ct = default) =>
        _db.PilotFeedbacks.IgnoreQueryFilters()
            .FirstOrDefaultAsync(f => f.FactoryId == factoryId && f.Id == feedbackId, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);
}
