using System.Diagnostics;
using MHE.Domain.Common;
using MHE.Domain.Enums;
using MHE.Domain.Routing;
using MHE.Domain.Tracking;

namespace MHE.UnitTests;

public sealed class KalmanAndHmmViterbiTests
{
    [Fact]
    public void KalmanFilter_NoisyStraightTrack_SignificantlyReducesRmsErrorVsRaw()
    {
        var filter = new KalmanGpsFilter2D();
        var parameters = new KalmanFilterParameters(ProcessNoiseAccelMps2: 0.45, MinMeasurementStdMeters: 4.0);
        var originLat = 22.0000;
        var originLon = 72.0000;
        var trueSpeedNorthMps = 4.0;
        var t0 = DateTimeOffset.Parse("2026-12-08T10:00:00Z");

        // Deterministic bounded sinusoidal/pseudo-noise laterally (+/- 10m) to keep unit test 100% deterministic
        double rawErrSqSum = 0;
        double filtErrSqSum = 0;
        KalmanDriverState? state = null;
        const int n = 30;

        for (var i = 0; i < n; i++)
        {
            var trueY = i * trueSpeedNorthMps; // 1 Hz -> 4m/step north
            var jitterX = ((i % 2 == 0 ? 1.0 : -1.0) * 8.5) + (2.5 * Math.Sin(i * 1.7));
            var jitterY = 2.0 * Math.Cos(i * 1.3);

            var (rawLat, rawLon) = GeoMath.FromLocalMeters(jitterX, trueY + jitterY, originLat, originLon);
            var (trueLat, trueLon) = GeoMath.FromLocalMeters(0.0, trueY, originLat, originLon);

            var res = filter.Step(state, rawLat, rawLon, accuracyMeters: 9.0, speedMps: null, headingDeg: null, t0.AddSeconds(i), parameters);
            state = res.NextState;

            var rawErr = GeoMath.HaversineMeters(rawLat, rawLon, trueLat, trueLon);
            var filtErr = GeoMath.HaversineMeters(res.FilteredLatitude, res.FilteredLongitude, trueLat, trueLon);

            rawErrSqSum += rawErr * rawErr;
            filtErrSqSum += filtErr * filtErr;
        }

        var rawRms = Math.Sqrt(rawErrSqSum / n);
        var filtRms = Math.Sqrt(filtErrSqSum / n);

        Assert.True(filtRms < rawRms * 0.65, $"Expected Kalman RMS ({filtRms:F2}m) < 65% of raw RMS ({rawRms:F2}m).");
    }

    [Fact]
    public void KalmanFilter_AttenuatesSingleOutlierSpike_AndResetsAfterTimeout()
    {
        var filter = new KalmanGpsFilter2D();
        var parameters = new KalmanFilterParameters(ResetTimeoutSeconds: 45.0);
        var t0 = DateTimeOffset.Parse("2026-12-08T10:00:00Z");

        KalmanDriverState? state = null;
        for (var i = 0; i < 6; i++)
        {
            var (lat, lon) = GeoMath.FromLocalMeters(0, i * 4.0, 22.0, 72.0);
            state = filter.Step(state, lat, lon, 4.0, 4.0, 0.0, t0.AddSeconds(i), parameters).NextState;
        }

        // Single huge lateral multipath spike (+45m east at t=6s)
        var (spikeLat, spikeLon) = GeoMath.FromLocalMeters(45.0, 24.0, 22.0, 72.0);
        var spikeRes = filter.Step(state, spikeLat, spikeLon, 8.0, 4.0, 0.0, t0.AddSeconds(6), parameters);
        var (true6Lat, true6Lon) = GeoMath.FromLocalMeters(0, 24.0, 22.0, 72.0);
        var attenuatedDist = GeoMath.HaversineMeters(spikeRes.FilteredLatitude, spikeRes.FilteredLongitude, true6Lat, true6Lon);

        Assert.True(attenuatedDist < 20.0, $"Expected single 45m outlier to be attenuated below 20m, actual {attenuatedDist:F2}m.");

        // After a long 90s gap (> ResetTimeoutSeconds), filter must reset cleanly at new coordinates
        var (newLat, newLon) = GeoMath.FromLocalMeters(150.0, 300.0, 22.0, 72.0);
        var resetRes = filter.Step(spikeRes.NextState, newLat, newLon, 5.0, 0.0, 0.0, t0.AddSeconds(96), parameters);
        Assert.True(resetRes.WasReset);
        Assert.Equal(newLat, resetRes.FilteredLatitude, 6);
        Assert.Equal(newLon, resetRes.FilteredLongitude, 6);
    }

    [Fact]
    public void HmmViterbi_ParallelAisles_DisambiguatesTopologicallyConnectedRoute_OverClosureOrDisconnect()
    {
        var facId = Guid.NewGuid();
        // West Aisle: N1 -> N2 -> N3 (one-way Northbound corridor)
        var n1 = MakeNode(facId, "N1", 0, 0);
        var n2 = MakeNode(facId, "N2", 0, 60);
        var n3 = MakeNode(facId, "N3", 0, 120);
        // Parallel East Aisle separated by 18m east, disconnected in the middle or wrong one-way Southbound!
        var eStart = MakeNode(facId, "E1", 18, 0);
        var eMid = MakeNode(facId, "E2", 18, 60);
        var eEnd = MakeNode(facId, "E3", 18, 120);

        var west1 = MakeEdge(facId, n1, n2, "W12", oneWay: true);
        var west2 = MakeEdge(facId, n2, n3, "W23", oneWay: true);
        // Opposite Southbound one-way on East aisle! Travel northbound should strongly favor West aisle via heading+connectivity!
        var eastOpp1 = MakeEdge(facId, eEnd, eMid, "EO1", oneWay: true);
        var eastOpp2 = MakeEdge(facId, eMid, eStart, "EO2", oneWay: true);

        var graph = BuildGraph(facId, [n1, n2, n3, eStart, eMid, eEnd], [west1, west2, eastOpp1, eastOpp2]);
        var matcher = new HmmMapMatcher();
        var t0 = DateTimeOffset.UtcNow;

        // Noisy sequence moving NORTH (heading 0 deg), slightly drifted 10m east (still closer to East if ignoring one-way/heading)
        var obs = Enumerable.Range(0, 8).Select(i =>
        {
            var (lat, lon) = GeoMath.FromLocalMeters(10.0, 10.0 + (i * 14.0), 22.0, 72.0);
            return (lat, lon, (double?)5.0, (double?)0.0, (double?)3.5, t0.AddSeconds(i * 3));
        }).ToList();

        var matchRes = matcher.MatchSequence(graph, obs, new MheRoutingConstraints("FL_3T"), new HmmParameters(ViterbiWindowSize: 8));
        Assert.True(matchRes.Succeeded);
        Assert.Contains(matchRes.MatchedEdgeId!.Value, new[] { west1.Id, west2.Id });
        Assert.All(matchRes.DecodedEdgeSequence, edgeId => Assert.Contains(edgeId, new[] { west1.Id, west2.Id }));
    }

    [Fact]
    public void HmmViterbi_IntersectionTurn_AndClosedRoadAndOffNetwork_BehaveCleanly()
    {
        var facId = Guid.NewGuid();
        var s = MakeNode(facId, "S", 0, 0);
        var corner = MakeNode(facId, "C", 0, 80);
        var east = MakeNode(facId, "E", 80, 80);
        var northClosed = MakeNode(facId, "NC", 0, 160);

        var eUp = MakeEdge(facId, s, corner, "E_UP", oneWay: false);
        var eRight = MakeEdge(facId, corner, east, "E_RIGHT", oneWay: false);
        var eClosed = MakeEdge(facId, corner, northClosed, "E_CLOSED", oneWay: false, status: RoadStatus.Closed);

        var graph = BuildGraph(facId, [s, corner, east, northClosed], [eUp, eRight, eClosed]);
        var matcher = new HmmMapMatcher();
        var t0 = DateTimeOffset.UtcNow;

        // Move up E_UP then turn right onto E_RIGHT (closed North road must NEVER be matched!)
        var seq = new List<(double, double, double?, double?, double?, DateTimeOffset)>
        {
            Pos(0, 15, 0, t0),
            Pos(2, 40, 0, t0.AddSeconds(5)),
            Pos(-2, 65, 5, t0.AddSeconds(10)),
            Pos(15, 78, 88, t0.AddSeconds(15)),
            Pos(45, 81, 90, t0.AddSeconds(20)),
            Pos(70, 79, 90, t0.AddSeconds(25))
        };

        var res = matcher.MatchSequence(graph, seq, new MheRoutingConstraints("FL_3T"));
        Assert.True(res.Succeeded);
        Assert.Equal(eRight.Id, res.MatchedEdgeId);
        Assert.DoesNotContain(eClosed.Id, res.DecodedEdgeSequence);
        Assert.True(res.Confidence >= 0.45, $"Expected high turn match confidence, got {res.Confidence}");

        // Far off-network coordinate -> low confidence / off-network
        var (farLat, farLon) = GeoMath.FromLocalMeters(500.0, 500.0, 22.0, 72.0);
        var farRes = matcher.MatchStep(graph, null, farLat, farLon, 5.0, 0.0, 2.0, new MheRoutingConstraints("FL_3T"), t0.AddSeconds(40));
        Assert.False(farRes.Succeeded);
        Assert.True(farRes.IsLowConfidence);
    }

    [Fact]
    public void SyntheticEvaluation_1000SequentialEpochs_HighAccuracy_AndLowLatency()
    {
        var facId = Guid.NewGuid();
        var n0 = MakeNode(facId, "N0", 0, 0);
        var n1 = MakeNode(facId, "N1", 0, 100);
        var n2 = MakeNode(facId, "N2", 100, 100);
        var e1 = MakeEdge(facId, n0, n1, "E01", oneWay: false);
        var e2 = MakeEdge(facId, n1, n2, "E12", oneWay: false);
        var graph = BuildGraph(facId, [n0, n1, n2], [e1, e2]);

        var filter = new KalmanGpsFilter2D();
        var matcher = new HmmMapMatcher();
        KalmanDriverState? kfState = null;
        ViterbiWindowState? hmmWin = null;
        var constraints = new MheRoutingConstraints("FL_3T");
        var t0 = DateTimeOffset.UtcNow;

        var sw = Stopwatch.StartNew();
        var correctEdges = 0;

        for (var i = 0; i < 1000; i++)
        {
            var leg = (i / 25) % 2; // Alternate back and forth along corridor cleanly
            var frac = (i % 25) / 25.0;
            var (tx, ty) = leg == 0 ? (0.0, frac * 100.0) : (frac * 100.0, 100.0);
            var hdg = leg == 0 ? 0.0 : 90.0;
            var jitterX = 4.0 * Math.Sin(i * 1.1);
            var jitterY = 4.0 * Math.Cos(i * 0.9);
            var (rawLat, rawLon) = GeoMath.FromLocalMeters(tx + jitterX, ty + jitterY, 22.0, 72.0);

            var kf = filter.Step(kfState, rawLat, rawLon, 6.0, 4.0, hdg, t0.AddSeconds(i));
            kfState = kf.NextState;

            var match = matcher.MatchStep(graph, hmmWin, kf.FilteredLatitude, kf.FilteredLongitude, 6.0, hdg, 4.0, constraints, t0.AddSeconds(i));
            hmmWin = match.NextWindowState;

            var expectedEdge = leg == 0 ? e1.Id : e2.Id;
            if (match.Succeeded && match.MatchedEdgeId == expectedEdge)
                correctEdges++;
        }

        sw.Stop();
        var meanMs = sw.Elapsed.TotalMilliseconds / 1000.0;
        var accuracy = correctEdges / 1000.0;

        Assert.True(accuracy >= 0.90, $"Expected synthetic map-match accuracy >= 90%, got {accuracy:P1}.");
        Assert.True(meanMs < 5.0, $"Expected mean pipeline epoch latency < 5.0ms, got {meanMs:F3}ms.");
    }

    private static (double, double, double?, double?, double?, DateTimeOffset) Pos(double xMeters, double yMeters, double hdg, DateTimeOffset ts)
    {
        var (lat, lon) = GeoMath.FromLocalMeters(xMeters, yMeters, 22.0, 72.0);
        return (lat, lon, 5.0, hdg, 3.0, ts);
    }

    private static RoadNodeModel MakeNode(Guid facId, string code, double xMeters, double yMeters)
    {
        var (lat, lon) = GeoMath.FromLocalMeters(xMeters, yMeters, 22.0, 72.0);
        return new RoadNodeModel(Guid.NewGuid(), facId, code, code, RoadNodeType.Intersection, lat, lon, false, true);
    }

    private static RoadEdgeModel MakeEdge(Guid facId, RoadNodeModel a, RoadNodeModel b, string code, bool oneWay, RoadStatus status = RoadStatus.Open)
    {
        var d = GeoMath.HaversineMeters(a.Latitude, a.Longitude, b.Latitude, b.Longitude);
        return new RoadEdgeModel(Guid.NewGuid(), facId, a.Id, b.Id, code, d, RoadType.MainAisle, oneWay, status, false, [], null, null, null, 4.0);
    }

    private static RoadGraph BuildGraph(Guid facId, IReadOnlyList<RoadNodeModel> nodes, IReadOnlyList<RoadEdgeModel> edges) =>
        new(facId, nodes.ToDictionary(n => n.Id), edges);
}
