using MHE.Domain.Common;

namespace MHE.Application.Modules.Tracking;

public sealed record DeviationEvaluationInput(
    IReadOnlyList<double[]> ActiveRoutePolyline,
    double Latitude,
    double Longitude,
    double? AccuracyMeters,
    DateTimeOffset SampleTimestampUtc,
    double DeviationThresholdMeters,
    int RequiredConsecutivePoints,
    int CurrentConsecutiveCount,
    DateTimeOffset? LastDeviationEventAt,
    double HysteresisCooldownSeconds = 30.0,
    double MaxAccuracyToleranceMeters = 35.0);

public sealed record DeviationEvaluationResult(
    bool Evaluated,
    bool IsIgnoredNoisySample,
    bool IsOffRouteSample,
    bool RecoveredToRoute,
    bool DeviationConfirmed,
    bool SuppressedByHysteresis,
    int NewConsecutiveCount,
    double DeviationDistanceMeters);

public interface IRouteDeviationDetector
{
    DeviationEvaluationResult Evaluate(DeviationEvaluationInput input);
}

/// <summary>
/// Evaluates route deviation using consecutive off-route confirmations,
/// GPS accuracy tolerances, cooldown hysteresis, and automatic recovery resets.
/// Kept decoupled from pathfinding for future Phase 7 Kalman + HMM/Viterbi enhancement.
/// </summary>
public sealed class RouteDeviationDetector : IRouteDeviationDetector
{
    public DeviationEvaluationResult Evaluate(DeviationEvaluationInput input)
    {
        if (input.ActiveRoutePolyline.Count < 2)
        {
            return new DeviationEvaluationResult(
                Evaluated: false,
                IsIgnoredNoisySample: false,
                IsOffRouteSample: false,
                RecoveredToRoute: false,
                DeviationConfirmed: false,
                SuppressedByHysteresis: false,
                NewConsecutiveCount: input.CurrentConsecutiveCount,
                DeviationDistanceMeters: 0.0);
        }

        // Ignore high-uncertainty GPS spikes so poor signal never causes false alerts or false resets
        if (input.AccuracyMeters.HasValue && input.AccuracyMeters.Value > input.MaxAccuracyToleranceMeters)
        {
            return new DeviationEvaluationResult(
                Evaluated: false,
                IsIgnoredNoisySample: true,
                IsOffRouteSample: false,
                RecoveredToRoute: false,
                DeviationConfirmed: false,
                SuppressedByHysteresis: false,
                NewConsecutiveCount: input.CurrentConsecutiveCount,
                DeviationDistanceMeters: 0.0);
        }

        var progress = GeoMath.ComputePolylineProgress(input.ActiveRoutePolyline, input.Latitude, input.Longitude);
        var dist = Math.Round(progress.DeviationDistanceMeters, 2);
        var accuracyMargin = input.AccuracyMeters.HasValue && input.AccuracyMeters.Value > 0
            ? Math.Min(input.AccuracyMeters.Value, 15.0)
            : 0.0;
        var effectiveThreshold = Math.Max(5.0, input.DeviationThresholdMeters) + accuracyMargin;

        if (progress.DeviationDistanceMeters <= effectiveThreshold)
        {
            return new DeviationEvaluationResult(
                Evaluated: true,
                IsIgnoredNoisySample: false,
                IsOffRouteSample: false,
                RecoveredToRoute: input.CurrentConsecutiveCount > 0,
                DeviationConfirmed: false,
                SuppressedByHysteresis: false,
                NewConsecutiveCount: 0,
                DeviationDistanceMeters: dist);
        }

        var required = Math.Max(1, input.RequiredConsecutivePoints);
        var nextCount = input.CurrentConsecutiveCount + 1;

        if (nextCount < required)
        {
            return new DeviationEvaluationResult(
                Evaluated: true,
                IsIgnoredNoisySample: false,
                IsOffRouteSample: true,
                RecoveredToRoute: false,
                DeviationConfirmed: false,
                SuppressedByHysteresis: false,
                NewConsecutiveCount: nextCount,
                DeviationDistanceMeters: dist);
        }

        if (input.LastDeviationEventAt.HasValue
            && (input.SampleTimestampUtc - input.LastDeviationEventAt.Value).TotalSeconds < input.HysteresisCooldownSeconds)
        {
            return new DeviationEvaluationResult(
                Evaluated: true,
                IsIgnoredNoisySample: false,
                IsOffRouteSample: true,
                RecoveredToRoute: false,
                DeviationConfirmed: false,
                SuppressedByHysteresis: true,
                NewConsecutiveCount: nextCount,
                DeviationDistanceMeters: dist);
        }

        return new DeviationEvaluationResult(
            Evaluated: true,
            IsIgnoredNoisySample: false,
            IsOffRouteSample: true,
            RecoveredToRoute: false,
            DeviationConfirmed: true,
            SuppressedByHysteresis: false,
            NewConsecutiveCount: 0,
            DeviationDistanceMeters: dist);
    }
}
