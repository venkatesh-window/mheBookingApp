using MHE.Domain.Common;
using MHE.Domain.Routing;

namespace MHE.Application.Modules.Tracking;

public sealed record EtaCalculationInput(
    IReadOnlyList<double[]> RoutePolyline,
    IReadOnlyList<Guid> RouteEdgeIds,
    double RouteTotalDistanceMeters,
    double RouteEstimatedDurationSeconds,
    bool HasValidRoute,
    RoadGraph? Graph,
    double? DriverLatitude,
    double? DriverLongitude,
    double? ObservedSpeedMps,
    double? AccuracyMeters,
    double MheDefaultSpeedMps,
    DateTimeOffset? LastLocationAtUtc,
    DateTimeOffset UtcNow,
    double StaleThresholdSeconds = 30.0,
    double PoorAccuracyWarningMeters = 50.0,
    double UnreliableAccuracyCutoffMeters = 120.0,
    double ArrivalProximityMeters = 15.0);

public sealed record EtaCalculationResult(
    double? RemainingDistanceMeters,
    double? EstimatedRemainingSeconds,
    DateTimeOffset? EstimatedArrivalAtUtc,
    DateTimeOffset? LastLocationAtUtc,
    string EtaStatus,
    string EtaConfidence,
    double DeviationFromRouteMeters);

public interface IEtaCalculatorService
{
    EtaCalculationResult CalculateEta(EtaCalculationInput input);
}

/// <summary>
/// Computes road-route ETA based on remaining distance along active A* path segments,
/// edge speed limits, bounded driver speed, GPS accuracy tolerance, and staleness rules.
/// </summary>
public sealed class EtaCalculatorService : IEtaCalculatorService
{
    public EtaCalculationResult CalculateEta(EtaCalculationInput input)
    {
        if (!input.HasValidRoute || input.RoutePolyline.Count == 0)
        {
            return new EtaCalculationResult(
                null,
                null,
                null,
                input.LastLocationAtUtc,
                "UNAVAILABLE",
                "UNAVAILABLE",
                double.PositiveInfinity);
        }

        if (input.DriverLatitude is null
            || input.DriverLongitude is null
            || !GeoMath.IsValidCoordinate(input.DriverLatitude.Value, input.DriverLongitude.Value))
        {
            return new EtaCalculationResult(
                Math.Round(input.RouteTotalDistanceMeters, 1),
                null,
                null,
                input.LastLocationAtUtc,
                "UNAVAILABLE",
                "UNAVAILABLE",
                double.PositiveInfinity);
        }

        var progress = GeoMath.ComputePolylineProgress(
            input.RoutePolyline,
            input.DriverLatitude.Value,
            input.DriverLongitude.Value);

        var remainingMeters = Math.Round(progress.RemainingDistanceMeters, 1);

        // If already arrived or zero-distance route
        if ((input.RouteTotalDistanceMeters <= 0.1 || remainingMeters <= input.ArrivalProximityMeters)
            && progress.DeviationDistanceMeters <= 35.0)
        {
            return new EtaCalculationResult(
                0.0,
                0.0,
                input.UtcNow,
                input.LastLocationAtUtc,
                "ARRIVED",
                "HIGH",
                Math.Round(progress.DeviationDistanceMeters, 2));
        }

        var ageSeconds = input.LastLocationAtUtc.HasValue
            ? (input.UtcNow - input.LastLocationAtUtc.Value).TotalSeconds
            : double.PositiveInfinity;

        if (ageSeconds > input.StaleThresholdSeconds)
        {
            return new EtaCalculationResult(
                remainingMeters,
                null,
                null,
                input.LastLocationAtUtc,
                "STALE_LOCATION",
                "LOW",
                Math.Round(progress.DeviationDistanceMeters, 2));
        }

        if (input.AccuracyMeters.HasValue && input.AccuracyMeters.Value > input.UnreliableAccuracyCutoffMeters)
        {
            return new EtaCalculationResult(
                remainingMeters,
                null,
                null,
                input.LastLocationAtUtc,
                "PROVISIONAL_LOW_ACCURACY",
                "LOW",
                Math.Round(progress.DeviationDistanceMeters, 2));
        }

        var mheCapSpeed = input.MheDefaultSpeedMps > 0 ? input.MheDefaultSpeedMps : 3.0;
        var baseDurationSeconds = ComputeSegmentRemainingDurationSeconds(
            input.RoutePolyline,
            input.RouteEdgeIds,
            input.RouteTotalDistanceMeters,
            input.RouteEstimatedDurationSeconds,
            input.Graph,
            progress,
            mheCapSpeed);

        var nominalSpeed = remainingMeters > 0 && baseDurationSeconds > 0
            ? remainingMeters / baseDurationSeconds
            : mheCapSpeed;

        bool isStationary = input.ObservedSpeedMps.HasValue && input.ObservedSpeedMps.Value >= 0 && input.ObservedSpeedMps.Value < 0.25;
        bool isMissingSpeed = !input.ObservedSpeedMps.HasValue || input.ObservedSpeedMps.Value < 0 || !double.IsFinite(input.ObservedSpeedMps.Value);

        double finalRemainingSeconds;
        string etaStatus;
        string etaConfidence;

        if (isStationary)
        {
            // Never divide by zero or predict infinite arrival while paused; use road-speed nominal estimate provisionally
            finalRemainingSeconds = Math.Round(baseDurationSeconds, 1);
            etaStatus = "STATIONARY";
            etaConfidence = "PROVISIONAL";
        }
        else if (isMissingSpeed)
        {
            finalRemainingSeconds = Math.Round(baseDurationSeconds, 1);
            etaStatus = "ON_TRACK";
            etaConfidence = "PROVISIONAL";
        }
        else
        {
            var clampedObserved = Math.Clamp(input.ObservedSpeedMps!.Value, 0.5, Math.Max(nominalSpeed, mheCapSpeed) * 1.15);
            var effectiveSpeed = (0.65 * nominalSpeed) + (0.35 * clampedObserved);
            finalRemainingSeconds = Math.Round(remainingMeters / Math.Max(0.4, effectiveSpeed), 1);
            etaStatus = "ON_TRACK";
            etaConfidence = "HIGH";
        }

        if (input.AccuracyMeters.HasValue && input.AccuracyMeters.Value > input.PoorAccuracyWarningMeters)
        {
            etaStatus = "PROVISIONAL_LOW_ACCURACY";
            etaConfidence = "PROVISIONAL";
        }

        finalRemainingSeconds = Math.Max(1.0, finalRemainingSeconds);

        return new EtaCalculationResult(
            remainingMeters,
            finalRemainingSeconds,
            input.UtcNow.AddSeconds(finalRemainingSeconds),
            input.LastLocationAtUtc,
            etaStatus,
            etaConfidence,
            Math.Round(progress.DeviationDistanceMeters, 2));
    }

    private static double ComputeSegmentRemainingDurationSeconds(
        IReadOnlyList<double[]> polyline,
        IReadOnlyList<Guid> edgeIds,
        double totalDistanceMeters,
        double totalEstimatedSeconds,
        RoadGraph? graph,
        GeoMath.PolylineProgress progress,
        double mheCapSpeed)
    {
        if (graph is not null
            && edgeIds.Count > 0
            && polyline.Count - 1 == edgeIds.Count
            && progress.ClosestSegmentIndex >= 0
            && progress.ClosestSegmentIndex < edgeIds.Count)
        {
            var edgeLookup = graph.Edges.ToDictionary(e => e.Id);
            double sumSeconds = 0;

            for (var seg = progress.ClosestSegmentIndex; seg < edgeIds.Count; seg++)
            {
                var a = polyline[seg];
                var b = polyline[seg + 1];
                var segDist = GeoMath.HaversineMeters(a[0], a[1], b[0], b[1]);
                if (seg == progress.ClosestSegmentIndex)
                {
                    segDist = GeoMath.HaversineMeters(
                        progress.SnappedLatitude,
                        progress.SnappedLongitude,
                        b[0],
                        b[1]);
                }

                var edgeLimit = edgeLookup.TryGetValue(edgeIds[seg], out var edgeModel)
                    ? edgeModel.SpeedLimitMps
                    : mheCapSpeed;

                var effSpeed = Math.Max(0.3, Math.Min(edgeLimit, mheCapSpeed));
                sumSeconds += segDist / effSpeed;
            }

            if (sumSeconds > 0 && double.IsFinite(sumSeconds))
                return sumSeconds;
        }

        if (totalDistanceMeters > 0 && totalEstimatedSeconds > 0)
        {
            var fractionRemaining = Math.Clamp(progress.RemainingDistanceMeters / totalDistanceMeters, 0.0, 1.0);
            return fractionRemaining * totalEstimatedSeconds;
        }

        return progress.RemainingDistanceMeters / Math.Max(0.3, mheCapSpeed);
    }
}
