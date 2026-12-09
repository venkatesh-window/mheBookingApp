using System.Collections.Concurrent;
using System.Diagnostics;
using MHE.Domain.Entities;
using MHE.Domain.Routing;
using MHE.Domain.Tracking;

namespace MHE.Application.Modules.Tracking;

public sealed record ProcessedGpsPoint(
    double RawLatitude,
    double RawLongitude,
    double FilteredLatitude,
    double FilteredLongitude,
    double? MatchedLatitude,
    double? MatchedLongitude,
    Guid? MatchedEdgeId,
    double? KalmanVelocityXMps,
    double? KalmanVelocityYMps,
    double? EffectiveSpeedMps,
    double? EffectiveHeadingDeg,
    double? MapMatchConfidence,
    string ProcessingMode,
    double PipelineLatencyMs);

public sealed class DriverTrackingPipelineService
{
    private sealed class PipelineStateBucket
    {
        public readonly object Sync = new();
        public KalmanDriverState? KalmanState;
        public ViterbiWindowState? ViterbiWindow;
    }

    private readonly IKalmanGpsFilter _kalman;
    private readonly IHmmMapMatcher _hmmMatcher;
    private readonly ConcurrentDictionary<(Guid FactoryId, Guid DriverId, Guid BookingScopeId), PipelineStateBucket> _states = new();

    public DriverTrackingPipelineService(IKalmanGpsFilter kalman, IHmmMapMatcher hmmMatcher)
    {
        _kalman = kalman;
        _hmmMatcher = hmmMatcher;
    }

    public ProcessedGpsPoint ProcessPoint(
        Guid factoryId,
        Guid driverId,
        Guid? bookingId,
        RoadGraph graph,
        MheRoutingConstraints constraints,
        double rawLatitude,
        double rawLongitude,
        double? accuracyMeters,
        double? speedMps,
        double? headingDeg,
        DateTimeOffset timestampUtc,
        bool advanceLiveState,
        TrackingOptions opts)
    {
        var sw = Stopwatch.StartNew();

        var kalmanParams = new KalmanFilterParameters(
            ProcessNoiseAccelMps2: opts.KalmanProcessNoiseAccelMps2,
            MinMeasurementStdMeters: opts.KalmanMinMeasurementStdMeters,
            MaxMeasurementStdMeters: opts.KalmanMaxMeasurementStdMeters,
            ResetTimeoutSeconds: opts.KalmanResetTimeoutSeconds);

        var hmmParams = new HmmParameters(
            CandidateRadiusMeters: opts.HmmCandidateRadiusMeters,
            MaxSnapDistanceMeters: opts.HmmMaxSnapDistanceMeters,
            SigmaZMeters: opts.HmmSigmaZMeters,
            BetaMeters: opts.HmmBetaMeters,
            ViterbiWindowSize: opts.HmmViterbiWindowSize,
            LowConfidenceThreshold: opts.HmmLowConfidenceThreshold);

        if (!advanceLiveState)
        {
            // Delayed / out-of-order offline backfill: preserve live online filter integrity, match spatially only
            Guid? offEdge = null;
            double? offMatchLat = null;
            double? offMatchLon = null;
            double? offConf = null;
            var mode = "RAW_BACKFILL";

            if (opts.EnableHmmViterbiMapMatching && graph.HasNavigableNetwork)
            {
                var single = _hmmMatcher.MatchStep(
                    graph, null, rawLatitude, rawLongitude, accuracyMeters, headingDeg, speedMps, constraints, timestampUtc, hmmParams);
                if (single.Succeeded && !single.IsLowConfidence)
                {
                    offEdge = single.MatchedEdgeId;
                    offMatchLat = single.MatchedLatitude;
                    offMatchLon = single.MatchedLongitude;
                    offConf = single.Confidence;
                    mode = "HMM_BACKFILL";
                }
            }

            sw.Stop();
            return new ProcessedGpsPoint(
                rawLatitude,
                rawLongitude,
                rawLatitude,
                rawLongitude,
                offMatchLat,
                offMatchLon,
                offEdge,
                null,
                null,
                speedMps,
                headingDeg,
                offConf,
                mode,
                Math.Round(sw.Elapsed.TotalMilliseconds, 3));
        }

        var bucket = _states.GetOrAdd((factoryId, driverId, bookingId ?? Guid.Empty), _ => new PipelineStateBucket());
        lock (bucket.Sync)
        {
            double filtLat = rawLatitude;
            double filtLon = rawLongitude;
            double? vx = null;
            double? vy = null;
            var effectiveSpeed = speedMps;
            var effectiveHeading = headingDeg;

            if (opts.EnableKalmanFilter)
            {
                var kfRes = _kalman.Step(
                    bucket.KalmanState,
                    rawLatitude,
                    rawLongitude,
                    accuracyMeters,
                    speedMps,
                    headingDeg,
                    timestampUtc,
                    kalmanParams);

                bucket.KalmanState = kfRes.NextState;
                filtLat = kfRes.FilteredLatitude;
                filtLon = kfRes.FilteredLongitude;
                vx = kfRes.VelocityXMps;
                vy = kfRes.VelocityYMps;

                if ((!effectiveSpeed.HasValue || effectiveSpeed.Value <= 0.0) && kfRes.EstimatedSpeedMps >= 0.35)
                {
                    effectiveSpeed = kfRes.EstimatedSpeedMps;
                }

                if (!effectiveHeading.HasValue && kfRes.EstimatedSpeedMps >= 0.35)
                {
                    effectiveHeading = kfRes.EstimatedHeadingDeg;
                }
            }

            Guid? matchedEdgeId = null;
            double? matchedLat = null;
            double? matchedLon = null;
            double? matchConfidence = null;
            var processingMode = opts.EnableKalmanFilter ? "KALMAN_ONLY" : "RAW";

            if (opts.EnableHmmViterbiMapMatching && graph.HasNavigableNetwork)
            {
                var hmmRes = _hmmMatcher.MatchStep(
                    graph,
                    bucket.ViterbiWindow,
                    filtLat,
                    filtLon,
                    accuracyMeters,
                    effectiveHeading,
                    effectiveSpeed,
                    constraints,
                    timestampUtc,
                    hmmParams);

                bucket.ViterbiWindow = hmmRes.NextWindowState;
                matchConfidence = hmmRes.Confidence;

                if (hmmRes.Succeeded)
                {
                    matchedEdgeId = hmmRes.MatchedEdgeId;
                    if (!hmmRes.IsLowConfidence)
                    {
                        matchedLat = hmmRes.MatchedLatitude;
                        matchedLon = hmmRes.MatchedLongitude;
                        processingMode = opts.EnableKalmanFilter ? "KALMAN_HMM_VITERBI" : "HMM_VITERBI";
                    }
                    else
                    {
                        // Off-network / low-confidence candidate: expose smoothed position without snapping erroneously far
                        processingMode = opts.EnableKalmanFilter ? "KALMAN_LOW_CONFIDENCE" : "RAW_LOW_CONFIDENCE";
                    }
                }
            }

            sw.Stop();
            return new ProcessedGpsPoint(
                rawLatitude,
                rawLongitude,
                filtLat,
                filtLon,
                matchedLat,
                matchedLon,
                matchedEdgeId,
                vx,
                vy,
                effectiveSpeed,
                effectiveHeading,
                matchConfidence,
                processingMode,
                Math.Round(sw.Elapsed.TotalMilliseconds, 3));
        }
    }

    public static (double Latitude, double Longitude) ResolveEffectiveCoordinates(DriverLocation loc) =>
        (loc.MatchedLatitude ?? loc.FilteredLatitude ?? loc.RawLatitude,
         loc.MatchedLongitude ?? loc.FilteredLongitude ?? loc.RawLongitude);

    public static (double Latitude, double Longitude) ResolveEffectiveCoordinates(ProcessedGpsPoint p) =>
        (p.MatchedLatitude ?? p.FilteredLatitude,
         p.MatchedLongitude ?? p.FilteredLongitude);
}
