using Microsoft.EntityFrameworkCore;
using MHE.Application.Modules.Analytics;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.Infrastructure.Repositories;

public sealed class OperationalIntelligenceRepository : IOperationalIntelligenceRepository
{
    private readonly MheDbContext _db;

    public OperationalIntelligenceRepository(MheDbContext db) => _db = db;

    public async Task<OperationalIntelligenceDataset> LoadDatasetAsync(
        Guid factoryId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? mheTypeId,
        CancellationToken ct = default)
    {
        var dispatchCfg = await _db.FactoryDispatchConfigs
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.FactoryId == factoryId, ct)
            ?? new FactoryDispatchConfig { FactoryId = factoryId };

        var assetsQuery = _db.MheAssets
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(a => a.MheType)
            .Where(a => a.FactoryId == factoryId);
        if (mheTypeId.HasValue)
            assetsQuery = assetsQuery.Where(a => a.MheTypeId == mheTypeId.Value);

        var assets = await assetsQuery
            .Select(a => new IntelligenceAssetSnapshot(
                a.Id,
                a.AssetNumber,
                a.MheTypeId,
                a.MheType.Code,
                a.MheType.Name,
                a.OperationalStatus))
            .ToListAsync(ct);

        var drivers = await _db.DriverFactoryAssignments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(da => da.FactoryId == factoryId && da.IsActive)
            .Select(da => new IntelligenceDriverSnapshot(
                da.DriverId,
                da.Driver.DriverCode,
                da.Driver.DisplayName,
                da.Driver.IsActive))
            .ToListAsync(ct);

        var bookingsQuery = _db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.FactoryId == factoryId && b.CreatedAt >= fromUtc && b.CreatedAt <= toUtc);
        if (mheTypeId.HasValue)
            bookingsQuery = bookingsQuery.Where(b => b.MheTypeId == mheTypeId.Value);

        var bookings = await bookingsQuery
            .Select(b => new IntelligenceBookingSnapshot(
                b.Id,
                b.BookingReference,
                b.MheTypeId,
                b.MheType.Code,
                b.Status,
                b.IsScheduled,
                b.ScheduledStartAt,
                b.DispatchAttemptNumber,
                b.CreatedAt,
                b.DispatchStartedAt,
                b.AcceptedAt,
                b.PickupVerifiedAt,
                b.CompletedAt,
                b.AssignedDriverId,
                b.AllocatedMheAssetId,
                b.Locations
                    .Where(l => l.Role == BookingLocationRole.Pickup)
                    .Select(l => l.Label)
                    .FirstOrDefault() ?? "PLANT_FLOOR"))
            .ToListAsync(ct);

        var bookingIds = bookings.Select(b => b.BookingId).ToHashSet();

        var assignmentsQuery = _db.BookingAssignments
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.FactoryId == factoryId
                        && a.AssignedAt <= toUtc
                        && (a.ReleasedAt == null || a.ReleasedAt >= fromUtc));
        if (mheTypeId.HasValue)
            assignmentsQuery = assignmentsQuery.Where(a => a.MheAsset.MheTypeId == mheTypeId.Value);

        var assignments = await assignmentsQuery
            .Select(a => new IntelligenceAssignmentSnapshot(
                a.BookingId,
                a.MheAssetId,
                a.DriverId,
                a.AssignedAt,
                a.ReleasedAt,
                a.Booking.Status,
                a.Booking.PickupVerifiedAt))
            .ToListAsync(ct);

        var offers = bookingIds.Count == 0
            ? new List<IntelligenceOfferSnapshot>()
            : await _db.BookingDriverNotifications
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(n => n.FactoryId == factoryId && bookingIds.Contains(n.BookingId))
                .Select(n => new IntelligenceOfferSnapshot(n.BookingId, n.ResponseStatus))
                .ToListAsync(ct);

        var routes = bookingIds.Count == 0
            ? new List<IntelligenceRouteSnapshot>()
            : await _db.Routes
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.FactoryId == factoryId && r.IsActive && bookingIds.Contains(r.BookingId))
                .Select(r => new IntelligenceRouteSnapshot(r.BookingId, r.LegType.ToSnakeUpper(), r.TotalDistanceMeters))
                .ToListAsync(ct);

        var gpsSamples = await _db.DriverLocations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.FactoryId == factoryId && l.ClientTimestampUtc >= fromUtc && l.ClientTimestampUtc <= toUtc)
            .OrderBy(l => l.ClientTimestampUtc)
            .Select(l => new IntelligenceGpsSnapshot(
                l.BookingId,
                l.DriverId,
                l.MatchedLatitude ?? l.FilteredLatitude ?? l.RawLatitude,
                l.MatchedLongitude ?? l.FilteredLongitude ?? l.RawLongitude,
                l.AccuracyMeters,
                l.MapMatchConfidence,
                l.ClientTimestampUtc))
            .ToListAsync(ct);

        var edgeMap = await _db.FactoryRoadEdges
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(e => e.FactoryId == factoryId)
            .Select(e => new { e.Id, e.EdgeCode, RoadType = e.RoadType.ToSnakeUpper() })
            .ToDictionaryAsync(e => e.Id, ct);

        var rawDeviations = await _db.RouteDeviationEvents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.FactoryId == factoryId && d.DetectedAt >= fromUtc && d.DetectedAt <= toUtc)
            .Select(d => new { d.DriverId, d.MatchedEdgeId })
            .ToListAsync(ct);

        var deviations = rawDeviations
            .Select(d =>
            {
                if (d.MatchedEdgeId.HasValue && edgeMap.TryGetValue(d.MatchedEdgeId.Value, out var edge))
                    return new IntelligenceDeviationSnapshot(d.DriverId, edge.EdgeCode, edge.RoadType);
                return new IntelligenceDeviationSnapshot(d.DriverId, "UNMATCHED_CORRIDOR", "UNKNOWN");
            })
            .ToList();

        var maintenanceAlerts = await _db.OperationalAlerts
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.FactoryId == factoryId
                        && a.AlertType == OperationalAlertType.MaintenanceBlock
                        && a.FirstOccurredAt <= toUtc
                        && (a.ResolvedAt == null || a.ResolvedAt >= fromUtc))
            .Select(a => new IntelligenceMaintenanceAlertSnapshot(a.MheAssetId, a.FirstOccurredAt, a.ResolvedAt))
            .ToListAsync(ct);

        return new OperationalIntelligenceDataset(
            dispatchCfg,
            assets,
            drivers,
            bookings,
            assignments,
            offers,
            routes,
            gpsSamples,
            deviations,
            maintenanceAlerts);
    }

    public async Task<IReadOnlyList<(DateTimeOffset CreatedAt, BookingStatus Status)>> LoadHistoricalBookingTimestampsAsync(
        Guid factoryId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken ct = default)
    {
        var rows = await _db.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(b => b.FactoryId == factoryId && b.CreatedAt >= fromUtc && b.CreatedAt <= toUtc)
            .Select(b => new { b.CreatedAt, b.Status })
            .ToListAsync(ct);

        return rows.Select(r => (r.CreatedAt, r.Status)).ToList();
    }
}
