using System.Collections.Concurrent;

namespace MHE.Application.Modules.Tracking;

public sealed class TrackingOptions
{
    public const string SectionName = "Tracking";

    public double MinBroadcastIntervalSeconds { get; set; } = 1.0;
    public double RouteDeviationCooldownSeconds { get; set; } = 30.0;
    public double MaxAccuracyForDeviationMeters { get; set; } = 35.0;
    public double MaxAcceptedAccuracyMeters { get; set; } = 500.0;
    public double PoorAccuracyWarningMeters { get; set; } = 50.0;
    public double UnreliableAccuracyCutoffMeters { get; set; } = 120.0;
    public double ArrivalProximityMeters { get; set; } = 15.0;
    public int LocationRetentionDays { get; set; } = 90;

    // Phase 7: Kalman Filter & HMM-Viterbi Map Matching Configuration
    public bool EnableKalmanFilter { get; set; } = true;
    public bool EnableHmmViterbiMapMatching { get; set; } = true;
    public double KalmanProcessNoiseAccelMps2 { get; set; } = 0.85;
    public double KalmanMinMeasurementStdMeters { get; set; } = 4.0;
    public double KalmanMaxMeasurementStdMeters { get; set; } = 80.0;
    public double KalmanResetTimeoutSeconds { get; set; } = 60.0;
    public double HmmCandidateRadiusMeters { get; set; } = 45.0;
    public double HmmMaxSnapDistanceMeters { get; set; } = 75.0;
    public double HmmSigmaZMeters { get; set; } = 12.0;
    public double HmmBetaMeters { get; set; } = 18.0;
    public int HmmViterbiWindowSize { get; set; } = 8;
    public double HmmLowConfidenceThreshold { get; set; } = 0.35;
}

public interface ITrackingBroadcastThrottler
{
    bool ShouldBroadcast(Guid bookingId, string currentEtaStatus, bool forceImmediate, DateTimeOffset utcNow, double minIntervalSeconds);
}

public sealed class TrackingBroadcastThrottler : ITrackingBroadcastThrottler
{
    private readonly ConcurrentDictionary<Guid, BroadcastState> _states = new();

    public bool ShouldBroadcast(
        Guid bookingId,
        string currentEtaStatus,
        bool forceImmediate,
        DateTimeOffset utcNow,
        double minIntervalSeconds)
    {
        if (minIntervalSeconds <= 0)
            forceImmediate = true;

        var nowState = new BroadcastState(utcNow, currentEtaStatus);
        if (!_states.TryGetValue(bookingId, out var prev))
        {
            _states[bookingId] = nowState;
            return true;
        }

        var elapsed = (utcNow - prev.LastBroadcastUtc).TotalSeconds;
        var statusChanged = !string.Equals(prev.LastEtaStatus, currentEtaStatus, StringComparison.Ordinal);

        if (forceImmediate || statusChanged || elapsed >= minIntervalSeconds)
        {
            _states[bookingId] = nowState;
            return true;
        }

        return false;
    }

    private sealed record BroadcastState(DateTimeOffset LastBroadcastUtc, string LastEtaStatus);
}
