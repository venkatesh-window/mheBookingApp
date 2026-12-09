using MHE.Application.Modules.Tracking;

namespace MHE.UnitTests;

public sealed class EtaAndDeviationUnitTests
{
    private readonly EtaCalculatorService _eta = new();
    private readonly RouteDeviationDetector _deviation = new();
    private readonly DateTimeOffset _now = new(2026, 12, 8, 11, 0, 0, TimeSpan.Zero);

    private static IReadOnlyList<double[]> StraightLineRoute() =>
    [
        [20.0000, 70.0000],
        [20.0010, 70.0000], // ~111.19m north
        [20.0020, 70.0000]  // ~222.39m total north
    ];

    [Fact]
    public void Eta_NormalMovement_ReturnsPositiveRemainingDistanceAndArrival()
    {
        var route = StraightLineRoute();
        var res = _eta.CalculateEta(new EtaCalculationInput(
            route,
            [],
            222.4,
            74.1,
            true,
            null,
            DriverLatitude: 20.0010,
            DriverLongitude: 70.0000, // halfway (~111m left)
            ObservedSpeedMps: 3.0,
            AccuracyMeters: 4.0,
            MheDefaultSpeedMps: 3.0,
            LastLocationAtUtc: _now.AddSeconds(-2),
            UtcNow: _now));

        Assert.InRange(res.RemainingDistanceMeters!.Value, 108.0, 115.0);
        Assert.InRange(res.EstimatedRemainingSeconds!.Value, 30.0, 45.0);
        Assert.NotNull(res.EstimatedArrivalAtUtc);
        Assert.Equal("ON_TRACK", res.EtaStatus);
        Assert.Equal("HIGH", res.EtaConfidence);
    }

    [Fact]
    public void Eta_StationaryAndMissingSpeed_NeverDivideByZeroOrExplode()
    {
        var route = StraightLineRoute();

        var stationary = _eta.CalculateEta(new EtaCalculationInput(
            route, [], 222.4, 74.1, true, null,
            20.0010, 70.0000, ObservedSpeedMps: 0.0, AccuracyMeters: 5.0,
            MheDefaultSpeedMps: 3.0, _now.AddSeconds(-3), _now));

        Assert.Equal("STATIONARY", stationary.EtaStatus);
        Assert.Equal("PROVISIONAL", stationary.EtaConfidence);
        Assert.InRange(stationary.EstimatedRemainingSeconds!.Value, 30.0, 45.0);

        var missingSpeed = _eta.CalculateEta(new EtaCalculationInput(
            route, [], 222.4, 74.1, true, null,
            20.0010, 70.0000, ObservedSpeedMps: null, AccuracyMeters: 5.0,
            MheDefaultSpeedMps: 3.0, _now.AddSeconds(-3), _now));

        Assert.Equal("ON_TRACK", missingSpeed.EtaStatus);
        Assert.Equal("PROVISIONAL", missingSpeed.EtaConfidence);
        Assert.InRange(missingSpeed.EstimatedRemainingSeconds!.Value, 30.0, 45.0);
    }

    [Fact]
    public void Eta_StaleGpsAndInvalidRoute_ReturnUnavailableArrivalTimestamp()
    {
        var route = StraightLineRoute();

        var stale = _eta.CalculateEta(new EtaCalculationInput(
            route, [], 222.4, 74.1, true, null,
            20.0010, 70.0000, ObservedSpeedMps: 2.5, AccuracyMeters: 5.0,
            MheDefaultSpeedMps: 3.0, _now.AddSeconds(-45), _now, StaleThresholdSeconds: 30));

        Assert.Equal("STALE_LOCATION", stale.EtaStatus);
        Assert.Equal("LOW", stale.EtaConfidence);
        Assert.Null(stale.EstimatedArrivalAtUtc);

        var noRoute = _eta.CalculateEta(new EtaCalculationInput(
            [], [], 0, 0, false, null,
            20.0010, 70.0000, ObservedSpeedMps: 2.5, AccuracyMeters: 5.0,
            MheDefaultSpeedMps: 3.0, _now.AddSeconds(-2), _now));

        Assert.Equal("UNAVAILABLE", noRoute.EtaStatus);
        Assert.Equal("UNAVAILABLE", noRoute.EtaConfidence);
        Assert.Null(noRoute.RemainingDistanceMeters);
        Assert.Null(noRoute.EstimatedArrivalAtUtc);
    }

    [Fact]
    public void Eta_ZeroRemainingDistanceAtArrival_ReturnsArrived()
    {
        var route = StraightLineRoute();

        var arrived = _eta.CalculateEta(new EtaCalculationInput(
            route, [], 222.4, 74.1, true, null,
            20.00195, 70.0000, ObservedSpeedMps: 0.5, AccuracyMeters: 3.0,
            MheDefaultSpeedMps: 3.0, _now.AddSeconds(-1), _now, ArrivalProximityMeters: 15.0));

        Assert.Equal("ARRIVED", arrived.EtaStatus);
        Assert.Equal(0.0, arrived.RemainingDistanceMeters);
        Assert.Equal(0.0, arrived.EstimatedRemainingSeconds);
        Assert.Equal(_now, arrived.EstimatedArrivalAtUtc);
    }

    [Fact]
    public void DeviationDetector_SmallFluctuationsAndSingleSpike_DoNotTriggerAlert()
    {
        var route = StraightLineRoute();

        // ~10m east deviation (under 25m threshold) -> on route
        var minor = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0010, 70.00010, AccuracyMeters: 5.0, _now, 25.0, 3, 1, null));
        Assert.False(minor.IsOffRouteSample);
        Assert.Equal(0, minor.NewConsecutiveCount);
        Assert.True(minor.RecoveredToRoute);

        // Single 60m east off-route spike -> count increments to 1, does NOT confirm yet!
        var single = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0010, 70.00060, AccuracyMeters: 5.0, _now.AddSeconds(2), 25.0, 3, 0, null));
        Assert.True(single.IsOffRouteSample);
        Assert.Equal(1, single.NewConsecutiveCount);
        Assert.False(single.DeviationConfirmed);

        // High inaccuracy noise spike (>35m accuracy) -> ignored without inflating count
        var noisy = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0010, 70.00200, AccuracyMeters: 60.0, _now.AddSeconds(3), 25.0, 3, 1, null));
        Assert.True(noisy.IsIgnoredNoisySample);
        Assert.Equal(1, noisy.NewConsecutiveCount);
        Assert.False(noisy.DeviationConfirmed);
    }

    [Fact]
    public void DeviationDetector_ConsecutivePointsConfirm_HysteresisSuppresses_RecoveryResets()
    {
        var route = StraightLineRoute();

        // Sample 1 off-route
        var s1 = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0010, 70.00060, 4.0, _now, 25.0, 3, 0, null));
        Assert.Equal(1, s1.NewConsecutiveCount);
        Assert.False(s1.DeviationConfirmed);

        // Sample 2 off-route
        var s2 = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0011, 70.00060, 4.0, _now.AddSeconds(3), 25.0, 3, s1.NewConsecutiveCount, null));
        Assert.Equal(2, s2.NewConsecutiveCount);
        Assert.False(s2.DeviationConfirmed);

        // Sample 3 off-route -> confirmed! Resets count to 0 cleanly
        var s3 = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0012, 70.00060, 4.0, _now.AddSeconds(6), 25.0, 3, s2.NewConsecutiveCount, null));
        Assert.True(s3.DeviationConfirmed);
        Assert.Equal(0, s3.NewConsecutiveCount);
        Assert.True(s3.DeviationDistanceMeters > 50.0);

        // Immediate burst 10s later (inside 30s cooldown) -> suppressed by hysteresis!
        var sup = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0013, 70.00060, 4.0, _now.AddSeconds(16), 25.0, 3, 2, _now.AddSeconds(6), HysteresisCooldownSeconds: 30.0));
        Assert.False(sup.DeviationConfirmed);
        Assert.True(sup.SuppressedByHysteresis);

        // Driver recovers onto active route -> resets streak
        var rec = _deviation.Evaluate(new DeviationEvaluationInput(
            route, 20.0014, 70.00002, 4.0, _now.AddSeconds(20), 25.0, 3, 2, _now.AddSeconds(6)));
        Assert.False(rec.IsOffRouteSample);
        Assert.True(rec.RecoveredToRoute);
        Assert.Equal(0, rec.NewConsecutiveCount);
    }
}
