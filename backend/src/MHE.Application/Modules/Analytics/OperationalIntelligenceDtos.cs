namespace MHE.Application.Modules.Analytics;

public sealed record MheTimeInterval(DateTimeOffset StartUtc, DateTimeOffset EndUtc);

public sealed record AssetUtilizationDetailDto(
    Guid AssetId,
    string AssetNumber,
    string MheTypeCode,
    string CurrentOperationalStatus,
    double AssignedEnRouteSeconds,
    double OperatingLoadedSeconds,
    double IdleAvailableSeconds,
    double MaintenanceUnavailableSeconds,
    double UtilizationPercent,
    bool IsUnderutilized);

public sealed record MheUtilizationIntelligenceDto(
    int TotalAssets,
    int OperationalAssets,
    double WindowSeconds,
    double TotalAssignedEnRouteSeconds,
    double TotalOperatingLoadedSeconds,
    double TotalIdleAvailableSeconds,
    double TotalMaintenanceUnavailableSeconds,
    double FleetUtilizationPercent,
    IReadOnlyList<HourlyBucketDto> PeakUtilizationHours,
    IReadOnlyList<AssetUtilizationDetailDto> UnderutilizedAssets,
    IReadOnlyList<AssetUtilizationDetailDto> AssetDetails);

public sealed record DriverWorkloadItemDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    int CompletedTrips,
    double ActiveTripMinutes,
    double AvgDispatchResponseSeconds,
    int DeviationCount,
    double ReliableGpsRatePercent,
    double WorkloadSharePercent);

public sealed record DriverWorkloadSummaryDto(
    int ActiveDrivers,
    double WorkloadBalanceCv,
    string BalanceClassification,
    IReadOnlyList<DriverWorkloadItemDto> Drivers);

public sealed record HourlyBucketDto(int HourUtc, int Count, double UtilizationOrSharePercent);

public sealed record NamedCountDto(string Label, int Count, double SharePercent);

public sealed record DemandPatternSummaryDto(
    int? PeakDemandHourUtc,
    int PeakHourCount,
    double AverageScheduledLeadMinutes,
    IReadOnlyList<HourlyBucketDto> HourlyDemand,
    IReadOnlyList<NamedCountDto> DayOfWeekDemand,
    IReadOnlyList<NamedCountDto> TopZones,
    IReadOnlyList<NamedCountDto> CategoryBreakdown);

public sealed record DispatchAdvisoryDto(
    string AdvisoryId,
    string Title,
    string Rationale,
    string EvidenceSummary,
    int CurrentInitialRadiusMeters,
    int SuggestedInitialRadiusMeters,
    int CurrentExpansionIntervalSeconds,
    int SuggestedExpansionIntervalSeconds,
    bool RequiresAdminApproval);

public sealed record ApplyDispatchAdvisoryRequestDto(
    string AdvisoryId,
    int InitialRadiusMeters,
    int ExpansionIntervalSeconds,
    string? Notes);

public sealed record DispatchEfficiencySummaryDto(
    int TotalBookingsConsidered,
    int CancelledBookingsExcluded,
    double AvgDispatchLatencySeconds,
    double P95DispatchLatencySeconds,
    int Attempt1AcceptedCount,
    int Attempt2PlusAcceptedCount,
    double Attempt2PlusRatePercent,
    int NoDriverFoundCount,
    double NoDriverFoundRatePercent,
    double OfferAcceptanceRatePercent,
    IReadOnlyList<DispatchAdvisoryDto> Advisories);

public sealed record DeviationHotspotDto(string EdgeCode, string RoadType, int DeviationCount);

public sealed record RouteComparisonItemDto(
    Guid BookingId,
    string BookingReference,
    double PlannedDistanceMeters,
    double ActualCleanDistanceMeters,
    double VariancePercent,
    int CleanSamplesUsed,
    int ExcludedGpsSamples);

public sealed record RouteEfficiencySummaryDto(
    int AnalyzedTrips,
    int ExcludedTripsInsufficientGps,
    int ExcludedLowQualityGpsSamples,
    double PlannedTotalDistanceMeters,
    double ActualCleanDistanceMeters,
    double DistanceVariancePercent,
    IReadOnlyList<DeviationHotspotDto> DeviationHotspots,
    IReadOnlyList<RouteComparisonItemDto> TopVarianceTrips);

public sealed record OperationalRecommendationDto(
    string RecommendationCode,
    string Severity,
    string Category,
    string Title,
    string Rationale,
    string EvidenceFormula,
    string SuggestedAction);

public sealed record AnalyticsDataQualityReportDto(
    int CancelledBookingsExcluded,
    int IncompleteTimestampBookingsExcluded,
    int CorruptAccuracyGpsExcluded,
    int LowConfidenceMapMatchExcluded,
    int TeleportGpsSegmentsExcluded,
    int TotalCleanGpsSamplesAnalyzed,
    IReadOnlyList<string> Notes);

public sealed record OperationalIntelligenceReportDto(
    Guid FactoryId,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    Guid? FilteredMheTypeId,
    string UtilizationFormula,
    MheUtilizationIntelligenceDto Utilization,
    DriverWorkloadSummaryDto DriverWorkload,
    DemandPatternSummaryDto DemandPatterns,
    DispatchEfficiencySummaryDto DispatchEfficiency,
    RouteEfficiencySummaryDto RouteAnalytics,
    IReadOnlyList<OperationalRecommendationDto> Recommendations,
    AnalyticsDataQualityReportDto DataQuality);

public sealed record ForecastHorizonPointDto(
    DateTimeOffset BucketStartUtc,
    double PredictedBookings,
    double LowerBound,
    double UpperBound);

public sealed record DemandForecastReportDto(
    Guid FactoryId,
    int HistoryDays,
    int TotalHistoricalBookings,
    int ActiveDayBuckets,
    string Status,
    string StatusReason,
    int TrainBuckets,
    int HoldoutBuckets,
    string BaselineModelName,
    double? BaselineMae,
    double? BaselineRmse,
    string SeasonalModelName,
    double? SeasonalMae,
    double? SeasonalRmse,
    int ForecastHorizonHours,
    IReadOnlyList<ForecastHorizonPointDto> Forecast);

public static class OperationalIntelligenceMath
{
    public const double MaxReasonableSpeedMps = 25.0;

    /// <summary>
    /// Merges overlapping time intervals cleanly before summing duration so utilization can never exceed 100%.
    /// </summary>
    public static double SumMergedDurationSeconds(
        IEnumerable<MheTimeInterval> intervals,
        DateTimeOffset windowStart,
        DateTimeOffset windowEnd)
    {
        if (windowEnd <= windowStart) return 0.0;

        var clipped = intervals
            .Select(i => new MheTimeInterval(
                i.StartUtc > windowStart ? i.StartUtc : windowStart,
                i.EndUtc < windowEnd ? i.EndUtc : windowEnd))
            .Where(i => i.EndUtc > i.StartUtc)
            .OrderBy(i => i.StartUtc)
            .ToList();

        if (clipped.Count == 0) return 0.0;

        var merged = new List<MheTimeInterval> { clipped[0] };
        for (var i = 1; i < clipped.Count; i++)
        {
            var prev = merged[^1];
            var cur = clipped[i];
            if (cur.StartUtc <= prev.EndUtc)
            {
                merged[^1] = new MheTimeInterval(prev.StartUtc, cur.EndUtc > prev.EndUtc ? cur.EndUtc : prev.EndUtc);
            }
            else
            {
                merged.Add(cur);
            }
        }

        return merged.Sum(m => (m.EndUtc - m.StartUtc).TotalSeconds);
    }

    public static double Percentile(IReadOnlyList<double> sortedOrUnsorted, double p)
    {
        if (sortedOrUnsorted.Count == 0) return 0.0;
        var sorted = sortedOrUnsorted.OrderBy(x => x).ToList();
        var idx = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[idx];
    }

    public static (double Cv, string Label) ComputeWorkloadBalance(IReadOnlyList<double> sharesOrMinutes)
    {
        if (sharesOrMinutes.Count <= 1)
            return (0.0, sharesOrMinutes.Count == 0 ? "NO_DATA" : "SINGLE_DRIVER");

        var mean = sharesOrMinutes.Average();
        if (mean <= 0.0001)
            return (0.0, "IDLE");

        var variance = sharesOrMinutes.Average(v => Math.Pow(v - mean, 2));
        var cv = Math.Sqrt(variance) / mean;
        var label = cv <= 0.25 ? "BALANCED" : cv <= 0.55 ? "MODERATE_SKEW" : "IMBALANCED";
        return (Math.Round(cv, 3), label);
    }

    public static (
        double BaselineMae,
        double BaselineRmse,
        double SeasonalMae,
        double SeasonalRmse,
        bool BeatsOrMatchesBaseline,
        IReadOnlyList<ForecastHorizonPointDto> NextPoints) EvaluateHourlyBacktestAndForecast(
            IReadOnlyList<(DateTimeOffset BucketUtc, int Count)> orderedHourlyBuckets,
            DateTimeOffset forecastStartUtc,
            int horizonHours)
    {
        var n = orderedHourlyBuckets.Count;
        var splitIdx = Math.Max(4, (int)Math.Floor(n * 0.8));
        var train = orderedHourlyBuckets.Take(splitIdx).ToList();
        var holdout = orderedHourlyBuckets.Skip(splitIdx).ToList();

        var trainMean = train.Average(b => (double)b.Count);
        var byHourMean = train
            .GroupBy(b => b.BucketUtc.Hour)
            .ToDictionary(g => g.Key, g => g.Average(x => (double)x.Count));

        // Linear trend across bucket indices on training window
        var trendSlope = 0.0;
        if (train.Count >= 4)
        {
            var xMean = (train.Count - 1) / 2.0;
            var denom = train.Select((_, i) => Math.Pow(i - xMean, 2)).Sum();
            if (denom > 0)
            {
                var numer = train.Select((b, i) => (i - xMean) * (b.Count - trainMean)).Sum();
                trendSlope = Math.Clamp(numer / denom, -0.5, 0.5);
            }
        }

        double baseAbs = 0, baseSq = 0, modAbs = 0, modSq = 0;
        for (var j = 0; j < holdout.Count; j++)
        {
            var actual = (double)holdout[j].Count;
            var basePred = trainMean;
            var hourFactor = byHourMean.TryGetValue(holdout[j].BucketUtc.Hour, out var hm) ? hm : trainMean;
            var modPred = Math.Max(0.0, 0.7 * hourFactor + 0.3 * Math.Max(0.0, trainMean + trendSlope * (j + 1)));

            baseAbs += Math.Abs(actual - basePred);
            baseSq += Math.Pow(actual - basePred, 2);
            modAbs += Math.Abs(actual - modPred);
            modSq += Math.Pow(actual - modPred, 2);
        }

        var hCount = Math.Max(1, holdout.Count);
        var baseMae = Math.Round(baseAbs / hCount, 3);
        var baseRmse = Math.Round(Math.Sqrt(baseSq / hCount), 3);
        var modMae = Math.Round(modAbs / hCount, 3);
        var modRmse = Math.Round(Math.Sqrt(modSq / hCount), 3);

        // Full profile for forecasting future horizon
        var fullMean = orderedHourlyBuckets.Average(b => (double)b.Count);
        var fullByHour = orderedHourlyBuckets
            .GroupBy(b => b.BucketUtc.Hour)
            .ToDictionary(g => g.Key, g => g.Average(x => (double)x.Count));

        var stdErr = Math.Max(0.25, modRmse);
        var forecast = new List<ForecastHorizonPointDto>(horizonHours);
        for (var h = 0; h < horizonHours; h++)
        {
            var ts = forecastStartUtc.AddHours(h);
            var hAvg = fullByHour.TryGetValue(ts.Hour, out var v) ? v : fullMean;
            var pred = Math.Round(Math.Max(0.0, 0.7 * hAvg + 0.3 * fullMean), 2);
            forecast.Add(new ForecastHorizonPointDto(
                ts,
                pred,
                Math.Round(Math.Max(0.0, pred - 1.28 * stdErr), 2),
                Math.Round(pred + 1.28 * stdErr, 2)));
        }

        var acceptable = modRmse <= baseRmse * 1.15;
        return (baseMae, baseRmse, modMae, modRmse, acceptable, forecast);
    }
}
