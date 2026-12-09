using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Tracking;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Analytics;

public sealed record IntelligenceAssetSnapshot(
    Guid AssetId,
    string AssetNumber,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    MheOperationalStatus OperationalStatus);

public sealed record IntelligenceDriverSnapshot(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    bool IsActive);

public sealed record IntelligenceBookingSnapshot(
    Guid BookingId,
    string BookingReference,
    Guid MheTypeId,
    string MheTypeCode,
    BookingStatus Status,
    bool IsScheduled,
    DateTimeOffset? ScheduledStartAt,
    int DispatchAttemptNumber,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DispatchStartedAt,
    DateTimeOffset? AcceptedAt,
    DateTimeOffset? PickupVerifiedAt,
    DateTimeOffset? CompletedAt,
    Guid? AssignedDriverId,
    Guid? AllocatedMheAssetId,
    string PickupLabel);

public sealed record IntelligenceAssignmentSnapshot(
    Guid BookingId,
    Guid MheAssetId,
    Guid DriverId,
    DateTimeOffset AssignedAt,
    DateTimeOffset? ReleasedAt,
    BookingStatus BookingStatus,
    DateTimeOffset? PickupVerifiedAt);

public sealed record IntelligenceOfferSnapshot(
    Guid BookingId,
    DriverNotificationResponseStatus ResponseStatus);

public sealed record IntelligenceRouteSnapshot(
    Guid BookingId,
    string LegType,
    double TotalDistanceMeters);

public sealed record IntelligenceGpsSnapshot(
    Guid? BookingId,
    Guid DriverId,
    double Latitude,
    double Longitude,
    double? AccuracyMeters,
    double? MapMatchConfidence,
    DateTimeOffset ClientTimestampUtc);

public sealed record IntelligenceDeviationSnapshot(
    Guid DriverId,
    string EdgeCode,
    string RoadType);

public sealed record IntelligenceMaintenanceAlertSnapshot(
    Guid? MheAssetId,
    DateTimeOffset FirstOccurredAt,
    DateTimeOffset? ResolvedAt);

public sealed record OperationalIntelligenceDataset(
    FactoryDispatchConfig DispatchConfig,
    IReadOnlyList<IntelligenceAssetSnapshot> Assets,
    IReadOnlyList<IntelligenceDriverSnapshot> Drivers,
    IReadOnlyList<IntelligenceBookingSnapshot> Bookings,
    IReadOnlyList<IntelligenceAssignmentSnapshot> Assignments,
    IReadOnlyList<IntelligenceOfferSnapshot> DriverOffers,
    IReadOnlyList<IntelligenceRouteSnapshot> Routes,
    IReadOnlyList<IntelligenceGpsSnapshot> GpsSamples,
    IReadOnlyList<IntelligenceDeviationSnapshot> Deviations,
    IReadOnlyList<IntelligenceMaintenanceAlertSnapshot> MaintenanceAlerts);

public interface IOperationalIntelligenceRepository
{
    Task<OperationalIntelligenceDataset> LoadDatasetAsync(
        Guid factoryId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? mheTypeId,
        CancellationToken ct = default);

    Task<IReadOnlyList<(DateTimeOffset CreatedAt, BookingStatus Status)>> LoadHistoricalBookingTimestampsAsync(
        Guid factoryId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken ct = default);
}

public sealed class OperationalIntelligenceService
{
    private readonly IOperationalIntelligenceRepository _repo;
    private readonly IFactoryRepository _factories;
    private readonly TrackingOptions _trackingOptions;
    private readonly AdminAccessGuard _guard;
    private readonly ICurrentFactoryContext _context;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public OperationalIntelligenceService(
        IOperationalIntelligenceRepository repo,
        IFactoryRepository factories,
        TrackingOptions trackingOptions,
        AdminAccessGuard guard,
        ICurrentFactoryContext context,
        IClock clock,
        IAuditLogger audit)
    {
        _repo = repo;
        _factories = factories;
        _trackingOptions = trackingOptions;
        _guard = guard;
        _context = context;
        _clock = clock;
        _audit = audit;
    }

    public async Task<OperationalIntelligenceReportDto> GetIntelligenceReportAsync(
        Guid? requestedFactoryId,
        DateTimeOffset? fromUtc,
        DateTimeOffset? toUtc,
        Guid? mheTypeId,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "VIEW_OPERATIONAL_INTELLIGENCE",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        var now = _clock.UtcNow;
        var to = toUtc ?? now;
        var from = fromUtc ?? to.AddDays(-7);
        if (to <= from)
            throw new AppDomainException("INVALID_DATE_RANGE", "'toUtc' must be strictly later than 'fromUtc'.", 400);

        var ds = await _repo.LoadDatasetAsync(factoryId, from, to, mheTypeId, ct);
        var windowSeconds = Math.Max(1.0, (to - from).TotalSeconds);
        var effectiveEnd = to < now ? to : now;

        // 1. MHE Utilization (overlap-merged, excludes Cancelled)
        var nonCancelledAssignments = ds.Assignments
            .Where(a => a.BookingStatus != BookingStatus.Cancelled)
            .ToList();

        var assetDetails = new List<AssetUtilizationDetailDto>();
        foreach (var asset in ds.Assets)
        {
            var assetAssignments = nonCancelledAssignments.Where(a => a.MheAssetId == asset.AssetId).ToList();

            var enRouteIntervals = new List<MheTimeInterval>();
            var loadedIntervals = new List<MheTimeInterval>();
            foreach (var asn in assetAssignments)
            {
                var end = asn.ReleasedAt ?? effectiveEnd;
                if (end <= asn.AssignedAt) continue;

                if (asn.PickupVerifiedAt.HasValue && asn.PickupVerifiedAt.Value > asn.AssignedAt && asn.PickupVerifiedAt.Value < end)
                {
                    enRouteIntervals.Add(new MheTimeInterval(asn.AssignedAt, asn.PickupVerifiedAt.Value));
                    loadedIntervals.Add(new MheTimeInterval(asn.PickupVerifiedAt.Value, end));
                }
                else if (asn.PickupVerifiedAt.HasValue && asn.PickupVerifiedAt.Value <= asn.AssignedAt)
                {
                    loadedIntervals.Add(new MheTimeInterval(asn.AssignedAt, end));
                }
                else
                {
                    enRouteIntervals.Add(new MheTimeInterval(asn.AssignedAt, end));
                }
            }

            var maintIntervals = ds.MaintenanceAlerts
                .Where(m => m.MheAssetId == asset.AssetId)
                .Select(m => new MheTimeInterval(m.FirstOccurredAt, m.ResolvedAt ?? effectiveEnd))
                .ToList();

            if (asset.OperationalStatus != MheOperationalStatus.Operational && maintIntervals.Count == 0)
            {
                maintIntervals.Add(new MheTimeInterval(from, effectiveEnd));
            }

            var enRouteSec = OperationalIntelligenceMath.SumMergedDurationSeconds(enRouteIntervals, from, to);
            var loadedSec = OperationalIntelligenceMath.SumMergedDurationSeconds(loadedIntervals, from, to);
            var activeMergedSec = OperationalIntelligenceMath.SumMergedDurationSeconds(
                enRouteIntervals.Concat(loadedIntervals), from, to);
            var maintSec = Math.Min(windowSeconds, OperationalIntelligenceMath.SumMergedDurationSeconds(maintIntervals, from, to));
            var idleSec = Math.Max(0.0, windowSeconds - activeMergedSec - maintSec);
            var availableDenom = Math.Max(1.0, windowSeconds - maintSec);
            var utilPct = asset.OperationalStatus == MheOperationalStatus.Retired
                ? 0.0
                : Math.Clamp(Math.Round((activeMergedSec / availableDenom) * 100.0, 2), 0.0, 100.0);

            assetDetails.Add(new AssetUtilizationDetailDto(
                asset.AssetId,
                asset.AssetNumber,
                asset.MheTypeCode,
                asset.OperationalStatus.ToSnakeUpper(),
                Math.Round(enRouteSec, 1),
                Math.Round(loadedSec, 1),
                Math.Round(idleSec, 1),
                Math.Round(maintSec, 1),
                utilPct,
                asset.OperationalStatus == MheOperationalStatus.Operational && utilPct < 20.0));
        }

        var opCount = ds.Assets.Count(a => a.OperationalStatus == MheOperationalStatus.Operational);
        var fleetEnRoute = assetDetails.Sum(x => x.AssignedEnRouteSeconds);
        var fleetLoaded = assetDetails.Sum(x => x.OperatingLoadedSeconds);
        var fleetIdle = assetDetails.Sum(x => x.IdleAvailableSeconds);
        var fleetMaint = assetDetails.Sum(x => x.MaintenanceUnavailableSeconds);
        var fleetAvailableDenom = Math.Max(1.0, assetDetails.Sum(x => x.AssignedEnRouteSeconds + x.OperatingLoadedSeconds + x.IdleAvailableSeconds));
        var fleetUtilPct = Math.Clamp(Math.Round(((fleetEnRoute + fleetLoaded) / fleetAvailableDenom) * 100.0, 2), 0.0, 100.0);

        // Peak utilization hours across active assignments
        var peakUtilHours = Enumerable.Range(0, 24).Select(hr =>
        {
            var hrCount = nonCancelledAssignments.Count(a => a.AssignedAt.UtcDateTime.Hour == hr);
            var pct = opCount > 0 ? Math.Min(100.0, Math.Round(hrCount * 100.0 / Math.Max(1, nonCancelledAssignments.Count), 1)) : 0.0;
            return new HourlyBucketDto(hr, hrCount, pct);
        }).ToList();

        var utilizationDto = new MheUtilizationIntelligenceDto(
            ds.Assets.Count,
            opCount,
            Math.Round(windowSeconds, 1),
            Math.Round(fleetEnRoute, 1),
            Math.Round(fleetLoaded, 1),
            Math.Round(fleetIdle, 1),
            Math.Round(fleetMaint, 1),
            fleetUtilPct,
            peakUtilHours,
            assetDetails.Where(x => x.IsUnderutilized).OrderBy(x => x.UtilizationPercent).ToList(),
            assetDetails.OrderByDescending(x => x.UtilizationPercent).ToList());

        // 2. Driver Performance & Balanced Workload
        var gpsByDriver = ds.GpsSamples.GroupBy(g => g.DriverId).ToDictionary(g => g.Key, g => g.ToList());
        var rawDrivers = new List<(IntelligenceDriverSnapshot Driver, int Completed, double Minutes, double AvgResp, int Deviations, double GpsQuality)>();
        foreach (var drv in ds.Drivers)
        {
            var completedTrips = ds.Bookings.Count(b => b.AssignedDriverId == drv.DriverId && b.Status == BookingStatus.Completed);
            var drvAsn = nonCancelledAssignments
                .Where(a => a.DriverId == drv.DriverId)
                .Select(a => new MheTimeInterval(a.AssignedAt, a.ReleasedAt ?? effectiveEnd));
            var activeMin = Math.Round(OperationalIntelligenceMath.SumMergedDurationSeconds(drvAsn, from, to) / 60.0, 2);

            var respTimes = ds.Bookings
                .Where(b => b.AssignedDriverId == drv.DriverId && b.DispatchStartedAt.HasValue && b.AcceptedAt.HasValue && b.Status != BookingStatus.Cancelled)
                .Select(b => Math.Max(0.0, (b.AcceptedAt!.Value - b.DispatchStartedAt!.Value).TotalSeconds))
                .ToList();
            var avgResp = respTimes.Count > 0 ? Math.Round(respTimes.Average(), 1) : 0.0;
            var devCount = ds.Deviations.Count(d => d.DriverId == drv.DriverId);

            double gpsQual = 100.0;
            if (gpsByDriver.TryGetValue(drv.DriverId, out var samples) && samples.Count > 0)
            {
                var good = samples.Count(s =>
                    (!s.AccuracyMeters.HasValue || s.AccuracyMeters.Value <= _trackingOptions.UnreliableAccuracyCutoffMeters)
                    && (!s.MapMatchConfidence.HasValue || s.MapMatchConfidence.Value >= _trackingOptions.HmmLowConfidenceThreshold));
                gpsQual = Math.Round((good * 100.0) / samples.Count, 1);
            }

            rawDrivers.Add((drv, completedTrips, activeMin, avgResp, devCount, gpsQual));
        }

        var totalDrvMinutes = Math.Max(1.0, rawDrivers.Sum(r => r.Minutes));
        var (cv, balanceLabel) = OperationalIntelligenceMath.ComputeWorkloadBalance(rawDrivers.Select(r => r.Minutes).ToList());
        var driverDtos = rawDrivers
            .Select(r => new DriverWorkloadItemDto(
                r.Driver.DriverId,
                r.Driver.DriverCode,
                r.Driver.DisplayName,
                r.Completed,
                r.Minutes,
                r.AvgResp,
                r.Deviations,
                r.GpsQuality,
                rawDrivers.Sum(x => x.Minutes) > 0 ? Math.Round((r.Minutes * 100.0) / totalDrvMinutes, 1) : 0.0))
            .OrderByDescending(x => x.ActiveTripMinutes)
            .ToList();

        var driverSummary = new DriverWorkloadSummaryDto(ds.Drivers.Count, cv, balanceLabel, driverDtos);

        // 3. Demand Pattern Analytics (excludes Cancelled from active demand load? Or track non-cancelled demand cleanly!)
        var validBookings = ds.Bookings.Where(b => b.Status != BookingStatus.Cancelled).ToList();
        var cancelledCount = ds.Bookings.Count - validBookings.Count;

        var hourlyDemand = Enumerable.Range(0, 24).Select(hr =>
        {
            var c = validBookings.Count(b => b.CreatedAt.UtcDateTime.Hour == hr);
            return new HourlyBucketDto(hr, c, validBookings.Count > 0 ? Math.Round(c * 100.0 / validBookings.Count, 1) : 0.0);
        }).ToList();

        var peakHour = hourlyDemand.OrderByDescending(h => h.Count).FirstOrDefault();

        var dowDemand = validBookings
            .GroupBy(b => b.CreatedAt.UtcDateTime.DayOfWeek)
            .OrderBy(g => (int)g.Key)
            .Select(g => new NamedCountDto(g.Key.ToString().ToUpperInvariant(), g.Count(), validBookings.Count > 0 ? Math.Round(g.Count() * 100.0 / validBookings.Count, 1) : 0.0))
            .ToList();

        var topZones = validBookings
            .GroupBy(b => string.IsNullOrWhiteSpace(b.PickupLabel) ? "UNSPECIFIED" : b.PickupLabel)
            .OrderByDescending(g => g.Count())
            .Take(8)
            .Select(g => new NamedCountDto(g.Key, g.Count(), validBookings.Count > 0 ? Math.Round(g.Count() * 100.0 / validBookings.Count, 1) : 0.0))
            .ToList();

        var catBreakdown = validBookings
            .GroupBy(b => b.MheTypeCode)
            .OrderByDescending(g => g.Count())
            .Select(g => new NamedCountDto(g.Key, g.Count(), validBookings.Count > 0 ? Math.Round(g.Count() * 100.0 / validBookings.Count, 1) : 0.0))
            .ToList();

        var leadMinutes = validBookings
            .Where(b => b.IsScheduled && b.ScheduledStartAt.HasValue && b.ScheduledStartAt.Value > b.CreatedAt)
            .Select(b => (b.ScheduledStartAt!.Value - b.CreatedAt).TotalMinutes)
            .ToList();

        var demandSummary = new DemandPatternSummaryDto(
            peakHour is not null && peakHour.Count > 0 ? peakHour.HourUtc : null,
            peakHour?.Count ?? 0,
            leadMinutes.Count > 0 ? Math.Round(leadMinutes.Average(), 1) : 0.0,
            hourlyDemand,
            dowDemand,
            topZones,
            catBreakdown);

        // 4. Dispatch Efficiency & Advisory Recommendations
        var latencySamples = validBookings
            .Where(b => b.DispatchStartedAt.HasValue && b.AcceptedAt.HasValue && b.AcceptedAt.Value >= b.DispatchStartedAt.Value)
            .Select(b => (b.AcceptedAt!.Value - b.DispatchStartedAt!.Value).TotalSeconds)
            .ToList();

        var incompleteTimestampCount = validBookings.Count(b => b.Status == BookingStatus.Completed && (!b.AcceptedAt.HasValue || !b.CompletedAt.HasValue));
        var acceptedBookings = validBookings.Where(b => b.AcceptedAt.HasValue).ToList();
        var att1 = acceptedBookings.Count(b => b.DispatchAttemptNumber <= 1);
        var att2Plus = acceptedBookings.Count(b => b.DispatchAttemptNumber >= 2);
        var ndfCount = validBookings.Count(b => b.Status == BookingStatus.DriverNotFound);
        var att2Rate = acceptedBookings.Count > 0 ? Math.Round((att2Plus * 100.0) / acceptedBookings.Count, 1) : 0.0;
        var ndfRate = validBookings.Count > 0 ? Math.Round((ndfCount * 100.0) / validBookings.Count, 1) : 0.0;

        var totalOffers = ds.DriverOffers.Count;
        var acceptedOffers = ds.DriverOffers.Count(o => o.ResponseStatus == DriverNotificationResponseStatus.Accepted);
        var offerAccRate = totalOffers > 0 ? Math.Round((acceptedOffers * 100.0) / totalOffers, 1) : 0.0;

        var advisories = BuildDispatchAdvisories(ds.DispatchConfig, validBookings.Count, att2Rate, ndfRate, latencySamples);

        var dispatchSummary = new DispatchEfficiencySummaryDto(
            validBookings.Count,
            cancelledCount,
            latencySamples.Count > 0 ? Math.Round(latencySamples.Average(), 1) : 0.0,
            Math.Round(OperationalIntelligenceMath.Percentile(latencySamples, 0.95), 1),
            att1,
            att2Plus,
            att2Rate,
            ndfCount,
            ndfRate,
            offerAccRate,
            advisories);

        // 5. Route & GPS Cleanliness Analytics
        var corruptAccuracyExcluded = 0;
        var lowConfidenceExcluded = 0;
        var teleportExcluded = 0;
        var totalCleanGps = 0;
        var excludedTripsGps = 0;

        var cleanSamplesByBooking = new Dictionary<Guid, List<IntelligenceGpsSnapshot>>();
        var excludedByBooking = new Dictionary<Guid, int>();

        foreach (var grp in ds.GpsSamples.Where(s => s.BookingId.HasValue).GroupBy(s => s.BookingId!.Value))
        {
            var clean = new List<IntelligenceGpsSnapshot>();
            var excluded = 0;
            IntelligenceGpsSnapshot? prevValid = null;

            foreach (var pt in grp.OrderBy(x => x.ClientTimestampUtc))
            {
                if (pt.AccuracyMeters.HasValue && pt.AccuracyMeters.Value > _trackingOptions.UnreliableAccuracyCutoffMeters)
                {
                    corruptAccuracyExcluded++;
                    excluded++;
                    continue;
                }

                if (pt.MapMatchConfidence.HasValue && pt.MapMatchConfidence.Value < _trackingOptions.HmmLowConfidenceThreshold)
                {
                    lowConfidenceExcluded++;
                    excluded++;
                    continue;
                }

                if (prevValid is not null)
                {
                    var dt = (pt.ClientTimestampUtc - prevValid.ClientTimestampUtc).TotalSeconds;
                    var dist = GeoMath.HaversineMeters(prevValid.Latitude, prevValid.Longitude, pt.Latitude, pt.Longitude);
                    if (dt > 0 && (dist / dt) > OperationalIntelligenceMath.MaxReasonableSpeedMps)
                    {
                        teleportExcluded++;
                        excluded++;
                        continue;
                    }
                }

                clean.Add(pt);
                prevValid = pt;
                totalCleanGps++;
            }

            cleanSamplesByBooking[grp.Key] = clean;
            excludedByBooking[grp.Key] = excluded;
        }

        var bookingRefMap = ds.Bookings.ToDictionary(b => b.BookingId, b => b.BookingReference);
        var plannedTotal = 0.0;
        var actualTotal = 0.0;
        var routeComparisons = new List<RouteComparisonItemDto>();

        foreach (var routeGrp in ds.Routes.GroupBy(r => r.BookingId))
        {
            var plannedMeters = routeGrp.Sum(r => r.TotalDistanceMeters);
            cleanSamplesByBooking.TryGetValue(routeGrp.Key, out var cleanPts);
            excludedByBooking.TryGetValue(routeGrp.Key, out var exCount);

            if (cleanPts is null || cleanPts.Count < 2)
            {
                excludedTripsGps++;
                continue;
            }

            var actualMeters = 0.0;
            for (var i = 1; i < cleanPts.Count; i++)
            {
                actualMeters += GeoMath.HaversineMeters(
                    cleanPts[i - 1].Latitude, cleanPts[i - 1].Longitude,
                    cleanPts[i].Latitude, cleanPts[i].Longitude);
            }

            plannedTotal += plannedMeters;
            actualTotal += actualMeters;
            var variance = plannedMeters > 1.0 ? Math.Round(((actualMeters - plannedMeters) / plannedMeters) * 100.0, 1) : 0.0;
            routeComparisons.Add(new RouteComparisonItemDto(
                routeGrp.Key,
                bookingRefMap.TryGetValue(routeGrp.Key, out var bRef) ? bRef : routeGrp.Key.ToString("N")[..8],
                Math.Round(plannedMeters, 1),
                Math.Round(actualMeters, 1),
                variance,
                cleanPts.Count,
                exCount));
        }

        var overallDistVar = plannedTotal > 1.0 ? Math.Round(((actualTotal - plannedTotal) / plannedTotal) * 100.0, 1) : 0.0;
        var devHotspots = ds.Deviations
            .GroupBy(d => new { d.EdgeCode, d.RoadType })
            .OrderByDescending(g => g.Count())
            .Take(8)
            .Select(g => new DeviationHotspotDto(g.Key.EdgeCode, g.Key.RoadType, g.Count()))
            .ToList();

        var routeSummary = new RouteEfficiencySummaryDto(
            routeComparisons.Count,
            excludedTripsGps,
            corruptAccuracyExcluded + lowConfidenceExcluded + teleportExcluded,
            Math.Round(plannedTotal, 1),
            Math.Round(actualTotal, 1),
            overallDistVar,
            devHotspots,
            routeComparisons.OrderByDescending(r => Math.Abs(r.VariancePercent)).Take(10).ToList());

        // 6. Explainable Resource Recommendations
        var recommendations = BuildResourceRecommendations(
            utilizationDto, driverSummary, demandSummary, dispatchSummary, routeSummary);

        // 7. Data Quality Notes
        var dqNotes = new List<string>();
        if (cancelledCount > 0)
            dqNotes.Add($"Excluded {cancelledCount} cancelled booking(s) from dispatch efficiency and fleet utilization calculations.");
        if (corruptAccuracyExcluded + lowConfidenceExcluded + teleportExcluded > 0)
            dqNotes.Add($"Excluded {corruptAccuracyExcluded + lowConfidenceExcluded + teleportExcluded} GPS sample(s) exceeding quality gates (accuracy>{_trackingOptions.UnreliableAccuracyCutoffMeters}m, mapConfidence<{_trackingOptions.HmmLowConfidenceThreshold}, or speed>{OperationalIntelligenceMath.MaxReasonableSpeedMps}m/s).");
        if (excludedTripsGps > 0)
            dqNotes.Add($"Excluded {excludedTripsGps} routed trip(s) from actual-vs-planned distance variance due to <2 clean GPS samples.");
        if (dqNotes.Count == 0)
            dqNotes.Add("All sampled bookings and GPS points in this window passed data quality gates.");

        var dq = new AnalyticsDataQualityReportDto(
            cancelledCount,
            incompleteTimestampCount,
            corruptAccuracyExcluded,
            lowConfidenceExcluded,
            teleportExcluded,
            totalCleanGps,
            dqNotes);

        return new OperationalIntelligenceReportDto(
            factoryId,
            from,
            to,
            mheTypeId,
            "MHE Utilization (%) = Merged(Assigned + Loaded Seconds) / (Window Seconds - Merged Maintenance Seconds) * 100",
            utilizationDto,
            driverSummary,
            demandSummary,
            dispatchSummary,
            routeSummary,
            recommendations,
            dq);
    }

    public async Task<DemandForecastReportDto> GetDemandForecastAsync(
        Guid? requestedFactoryId,
        int historyDays = 30,
        int horizonHours = 24,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "VIEW_DEMAND_FORECAST",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        historyDays = Math.Clamp(historyDays, 7, 180);
        horizonHours = Math.Clamp(horizonHours, 6, 168);

        var now = _clock.UtcNow;
        var from = now.AddDays(-historyDays);
        var rows = await _repo.LoadHistoricalBookingTimestampsAsync(factoryId, from, now, ct);
        var valid = rows.Where(r => r.Status != BookingStatus.Cancelled).ToList();

        var activeDayCount = valid.Select(r => r.CreatedAt.UtcDateTime.Date).Distinct().Count();
        var hourlyBuckets = valid
            .GroupBy(r => new DateTimeOffset(
                r.CreatedAt.UtcDateTime.Year,
                r.CreatedAt.UtcDateTime.Month,
                r.CreatedAt.UtcDateTime.Day,
                r.CreatedAt.UtcDateTime.Hour,
                0,
                0,
                TimeSpan.Zero))
            .Select(g => (BucketUtc: g.Key, Count: g.Count()))
            .OrderBy(x => x.BucketUtc)
            .ToList();

        if (activeDayCount < 7 || hourlyBuckets.Count < 14)
        {
            return new DemandForecastReportDto(
                factoryId,
                historyDays,
                valid.Count,
                activeDayCount,
                "INSUFFICIENT_HISTORICAL_DATA",
                $"Forecasting requires at least 7 distinct days and 14 hourly buckets of non-cancelled booking history (observed {activeDayCount} day(s), {hourlyBuckets.Count} bucket(s)).",
                0,
                0,
                "NaiveTrailingMeanBaseline",
                null,
                null,
                "SeasonalHourlyMovingAverage",
                null,
                null,
                horizonHours,
                Array.Empty<ForecastHorizonPointDto>());
        }

        var nextHourStart = new DateTimeOffset(
            now.UtcDateTime.Year, now.UtcDateTime.Month, now.UtcDateTime.Day, now.UtcDateTime.Hour, 0, 0, TimeSpan.Zero).AddHours(1);

        var (baseMae, baseRmse, modMae, modRmse, acceptable, nextPoints) =
            OperationalIntelligenceMath.EvaluateHourlyBacktestAndForecast(hourlyBuckets, nextHourStart, horizonHours);

        var split = Math.Max(4, (int)Math.Floor(hourlyBuckets.Count * 0.8));
        var holdoutCount = hourlyBuckets.Count - split;

        return new DemandForecastReportDto(
            factoryId,
            historyDays,
            valid.Count,
            activeDayCount,
            acceptable ? "READY" : "POOR_BACKTEST_ACCURACY",
            acceptable
                ? $"Backtest RMSE={modRmse} vs baseline RMSE={baseRmse} on {holdoutCount} holdout bucket(s)."
                : $"Seasonal model holdout RMSE={modRmse} did not outperform naive baseline RMSE={baseRmse}; expand history before relying on forecast.",
            split,
            holdoutCount,
            "NaiveTrailingMeanBaseline",
            baseMae,
            baseRmse,
            "SeasonalHourlyMovingAverage",
            modMae,
            modRmse,
            horizonHours,
            acceptable ? nextPoints : Array.Empty<ForecastHorizonPointDto>());
    }

    public async Task<FactoryDispatchConfigDto> ApplyDispatchAdvisoryAsync(
        Guid? requestedFactoryId,
        ApplyDispatchAdvisoryRequestDto request,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "APPLY_DISPATCH_ADVISORY",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator);

        if (request.InitialRadiusMeters is < 25 or > 2000)
            throw new AppDomainException("INVALID_INITIAL_RADIUS", "InitialRadiusMeters must be between 25m and 2000m.", 400);
        if (request.ExpansionIntervalSeconds is < 3 or > 120)
            throw new AppDomainException("INVALID_EXPANSION_INTERVAL", "ExpansionIntervalSeconds must be between 3s and 120s.", 400);

        var factory = await _factories.GetFactoryWithConfigAsync(factoryId, ct)
            ?? throw new AppDomainException("FACTORY_NOT_FOUND", "Target factory not found.", 404);

        var cfg = factory.DispatchConfig ?? throw new AppDomainException("DISPATCH_CONFIG_MISSING", "Dispatch config not initialized.", 404);
        var beforeInitial = cfg.InitialRadiusMeters;
        var beforeInterval = cfg.ExpansionIntervalSeconds;

        cfg.InitialRadiusMeters = Math.Min(request.InitialRadiusMeters, cfg.MaxRadiusMeters);
        cfg.ExpansionIntervalSeconds = request.ExpansionIntervalSeconds;
        cfg.UpdatedAt = _clock.UtcNow;

        await _factories.UpdateDispatchConfigAsync(cfg, ct);

        var actor = _context.DeviceOrStationCode ?? _context.AdminRole?.ToSnakeUpper() ?? "FACTORY_ADMIN";
        await _audit.LogAsync(
            factoryId,
            ActorType.FactoryAdmin,
            actor,
            "DISPATCH_ADVISORY_APPLIED",
            "FactoryDispatchConfig",
            cfg.Id.ToString(),
            metadata: new
            {
                request.AdvisoryId,
                beforeInitial,
                afterInitial = cfg.InitialRadiusMeters,
                beforeInterval,
                afterInterval = cfg.ExpansionIntervalSeconds,
                request.Notes
            },
            ct: ct);

        return new FactoryDispatchConfigDto(
            cfg.InitialRadiusMeters,
            cfg.RadiusIncrementMeters,
            cfg.ExpansionIntervalSeconds,
            cfg.MaxRadiusMeters,
            cfg.ScheduledReleaseLeadMinutes,
            cfg.ScheduledBookingGraceMinutes,
            cfg.OtpTtlSeconds,
            cfg.OtpMaxAttempts,
            cfg.DelayThresholdSeconds,
            cfg.RouteDeviationThresholdMeters,
            cfg.RouteDeviationConsecutivePoints,
            cfg.StaleLocationThresholdSeconds,
            cfg.DriverHeartbeatTtlSeconds,
            cfg.ReNotifyAfterRejection,
            cfg.RequireEmployeeDeliveryConfirmation,
            cfg.OtpResendCooldownSeconds,
            cfg.OtpLockoutSeconds,
            cfg.PickupGeofenceRadiusMeters,
            cfg.DeliveryGeofenceRadiusMeters,
            cfg.ArrivalMaxGpsAccuracyMeters,
            cfg.ArrivalMaxGpsAgeSeconds);
    }

    private static IReadOnlyList<DispatchAdvisoryDto> BuildDispatchAdvisories(
        FactoryDispatchConfig cfg,
        int validBookingsCount,
        double attempt2PlusRate,
        double noDriverFoundRate,
        IReadOnlyList<double> latencies)
    {
        var list = new List<DispatchAdvisoryDto>();
        if (validBookingsCount < 3)
            return list;

        if (attempt2PlusRate >= 35.0 && cfg.InitialRadiusMeters + cfg.RadiusIncrementMeters <= cfg.MaxRadiusMeters)
        {
            var suggestedRadius = Math.Min(cfg.MaxRadiusMeters, cfg.InitialRadiusMeters + cfg.RadiusIncrementMeters);
            list.Add(new DispatchAdvisoryDto(
                "WIDEN_INITIAL_RADIUS",
                $"Increase Initial Search Radius from {cfg.InitialRadiusMeters}m to {suggestedRadius}m",
                $"{attempt2PlusRate:F1}% of accepted bookings required radius expansion past {cfg.InitialRadiusMeters}m.",
                $"Attempt2PlusRate={attempt2PlusRate:F1}% >= 35% across {validBookingsCount} bookings",
                cfg.InitialRadiusMeters,
                suggestedRadius,
                cfg.ExpansionIntervalSeconds,
                cfg.ExpansionIntervalSeconds,
                RequiresAdminApproval: true));
        }

        if (noDriverFoundRate >= 15.0 && cfg.ExpansionIntervalSeconds > 8)
        {
            var fasterInterval = Math.Max(8, cfg.ExpansionIntervalSeconds - 3);
            list.Add(new DispatchAdvisoryDto(
                "ACCELERATE_EXPANSION_CADENCE",
                $"Reduce Expansion Interval from {cfg.ExpansionIntervalSeconds}s to {fasterInterval}s",
                $"No-driver-found rate reached {noDriverFoundRate:F1}%; slightly faster radius stepping exposes outer standby drivers earlier.",
                $"NoDriverFoundRate={noDriverFoundRate:F1}%, AvgLatency={(latencies.Count > 0 ? latencies.Average() : 0):F1}s",
                cfg.InitialRadiusMeters,
                cfg.InitialRadiusMeters,
                cfg.ExpansionIntervalSeconds,
                fasterInterval,
                RequiresAdminApproval: true));
        }

        return list;
    }

    private static IReadOnlyList<OperationalRecommendationDto> BuildResourceRecommendations(
        MheUtilizationIntelligenceDto util,
        DriverWorkloadSummaryDto workload,
        DemandPatternSummaryDto demand,
        DispatchEfficiencySummaryDto dispatch,
        RouteEfficiencySummaryDto route)
    {
        var recs = new List<OperationalRecommendationDto>();

        if (dispatch.NoDriverFoundRatePercent >= 15.0 && dispatch.TotalBookingsConsidered >= 3)
        {
            recs.Add(new OperationalRecommendationDto(
                "STAFFING_PEAK_GAP",
                "WARNING",
                "DISPATCH_CAPACITY",
                "High No-Driver-Found rate indicates operator/equipment shortfall during demand peaks",
                $"{dispatch.NoDriverFoundCount} of {dispatch.TotalBookingsConsidered} non-cancelled bookings ({dispatch.NoDriverFoundRatePercent:F1}%) exhausted search radius.",
                $"NoDriverFoundRate = {dispatch.NoDriverFoundCount}/{dispatch.TotalBookingsConsidered} = {dispatch.NoDriverFoundRatePercent:F1}% (threshold >= 15%); PeakHour={demand.PeakDemandHourUtc?.ToString("D2") ?? "--"}:00 UTC",
                "Cross-certify standby drivers or stagger shift breaks around the peak demand hour."));
        }

        if (util.FleetUtilizationPercent >= 75.0)
        {
            recs.Add(new OperationalRecommendationDto(
                "FLEET_SATURATION",
                "WARNING",
                "FLEET_CAPACITY",
                "Fleet utilization approaching saturation threshold",
                $"Sustained operational fleet utilization is {util.FleetUtilizationPercent:F1}% ({util.OperationalAssets} operational units).",
                $"Util = ({util.TotalAssignedEnRouteSeconds + util.TotalOperatingLoadedSeconds:F0}s) / ({util.TotalAssignedEnRouteSeconds + util.TotalOperatingLoadedSeconds + util.TotalIdleAvailableSeconds:F0}s) = {util.FleetUtilizationPercent:F1}% (>= 75%)",
                "Evaluate transferring underutilized units or provisioning additional MHE capacity in high-volume zones."));
        }
        else if (util.UnderutilizedAssets.Count >= 2 && dispatch.TotalBookingsConsidered >= 5)
        {
            recs.Add(new OperationalRecommendationDto(
                "REALLOCATE_UNDERUTILIZED_MHE",
                "INFO",
                "FLEET_OPTIMIZATION",
                $"{util.UnderutilizedAssets.Count} operational MHE units are below 20% utilization",
                $"Units such as {string.Join(", ", util.UnderutilizedAssets.Take(3).Select(a => a.AssetNumber))} sit idle over 80% of the window.",
                $"OperationalAssetsBelow20Pct={util.UnderutilizedAssets.Count}/{util.OperationalAssets}",
                "Reposition home bays closer to top pickup zones: " + string.Join(", ", demand.TopZones.Take(2).Select(z => z.Label)) + "."));
        }

        if (workload.BalanceClassification == "IMBALANCED")
        {
            recs.Add(new OperationalRecommendationDto(
                "WORKLOAD_IMBALANCE",
                "WARNING",
                "DRIVER_WORKLOAD",
                "Significant workload imbalance across active plant drivers",
                $"Driver workload Coefficient of Variation is {workload.WorkloadBalanceCv:F2} ({workload.BalanceClassification}).",
                $"WorkloadCV = StdDev(ActiveMinutes)/Mean(ActiveMinutes) = {workload.WorkloadBalanceCv:F2} (> 0.55)",
                "Review staging zone placement and driver break rotation so proximal offers distribute evenly."));
        }

        if (route.DeviationHotspots.Count > 0 && route.DeviationHotspots[0].DeviationCount >= 3)
        {
            var top = route.DeviationHotspots[0];
            recs.Add(new OperationalRecommendationDto(
                "CORRIDOR_CONGESTION_OR_OBSTRUCTION",
                "INFO",
                "ROUTE_NETWORK",
                $"Repeated route deviations observed near corridor {top.EdgeCode}",
                $"Corridor {top.EdgeCode} ({top.RoadType}) recorded {top.DeviationCount} off-route events during trips.",
                $"DeviationCount({top.EdgeCode}) = {top.DeviationCount} (>= 3)",
                $"Inspect physical aisle obstructions or update edge speed/status on {top.EdgeCode} in Fleet & Road Network."));
        }

        return recs;
    }
}
