using MHE.Domain.Common;
using MHE.Domain.Routing;

namespace MHE.Domain.Tracking;

public sealed record HmmParameters(
    double CandidateRadiusMeters = 45.0,
    double MaxSnapDistanceMeters = 75.0,
    double SigmaZMeters = 12.0,
    double BetaMeters = 18.0,
    int ViterbiWindowSize = 8,
    double LowConfidenceThreshold = 0.35,
    double HeadingWeightLogProb = 1.0);

public sealed record HmmCandidateState(
    Guid EdgeId,
    Guid FromNodeId,
    Guid ToNodeId,
    string EdgeCode,
    double ProjectedLatitude,
    double ProjectedLongitude,
    double PerpendicularDistanceMeters,
    double FractionT,
    double EdgeLengthMeters,
    double EdgeBearingDegrees,
    double EmissionLogProb);

public sealed record ViterbiObservationSlice(
    DateTimeOffset TimestampUtc,
    double ObservationLatitude,
    double ObservationLongitude,
    IReadOnlyList<HmmCandidateState> Candidates,
    double[] LogProbabilities);

public sealed record ViterbiWindowState(
    IReadOnlyList<ViterbiObservationSlice> Slices);

public sealed record MapMatchResult(
    bool Succeeded,
    Guid? MatchedEdgeId,
    double MatchedLatitude,
    double MatchedLongitude,
    double SnapDistanceMeters,
    double Confidence,
    bool IsLowConfidence,
    string ProcessingMode,
    IReadOnlyList<Guid> DecodedEdgeSequence,
    ViterbiWindowState? NextWindowState);

public interface IHmmMapMatcher
{
    MapMatchResult MatchStep(
        RoadGraph graph,
        ViterbiWindowState? previousWindow,
        double observationLatitude,
        double observationLongitude,
        double? accuracyMeters,
        double? headingDegrees,
        double? speedMps,
        MheRoutingConstraints constraints,
        DateTimeOffset timestampUtc,
        HmmParameters? parameters = null);

    MapMatchResult MatchSequence(
        RoadGraph graph,
        IReadOnlyList<(double Latitude, double Longitude, double? AccuracyMeters, double? HeadingDegrees, double? SpeedMps, DateTimeOffset TimestampUtc)> observations,
        MheRoutingConstraints constraints,
        HmmParameters? parameters = null);
}

/// <summary>
/// Hidden Markov Model (HMM) road map matcher paired with sliding-window log-space
/// Viterbi dynamic programming (Newson & Krumm 2009 formulation):
/// - Gaussian emission probability from orthogonal distance + heading alignment
/// - Exponential transition probability comparing road-network shortest path distance
///   against great-circle displacement between consecutive observations
/// - Respects directed one-way edges, closures, restrictions, and MHE constraints.
/// </summary>
public sealed class HmmMapMatcher : IHmmMapMatcher
{
    private const double NegativeInfinityFloor = -1e9;

    public MapMatchResult MatchStep(
        RoadGraph graph,
        ViterbiWindowState? previousWindow,
        double observationLatitude,
        double observationLongitude,
        double? accuracyMeters,
        double? headingDegrees,
        double? speedMps,
        MheRoutingConstraints constraints,
        DateTimeOffset timestampUtc,
        HmmParameters? parameters = null)
    {
        parameters ??= new HmmParameters();

        if (!GeoMath.IsValidCoordinate(observationLatitude, observationLongitude) || !graph.HasNavigableNetwork)
        {
            return new MapMatchResult(
                false, null, observationLatitude, observationLongitude, double.PositiveInfinity,
                0.0, true, "KALMAN_ONLY", [], previousWindow);
        }

        var searchRadius = Math.Clamp(
            Math.Max(parameters.CandidateRadiusMeters, (accuracyMeters ?? 10.0) * 2.0),
            parameters.CandidateRadiusMeters,
            parameters.MaxSnapDistanceMeters);

        var candidates = SelectCandidates(
            graph,
            observationLatitude,
            observationLongitude,
            searchRadius,
            accuracyMeters,
            headingDegrees,
            speedMps,
            constraints,
            parameters);

        if (candidates.Count == 0)
        {
            return new MapMatchResult(
                false, null, observationLatitude, observationLongitude, double.PositiveInfinity,
                0.0, true, "KALMAN_ONLY", [], new ViterbiWindowState([]));
        }

        var slices = previousWindow?.Slices is not null
            ? previousWindow.Slices.ToList()
            : new List<ViterbiObservationSlice>();

        var nCurr = candidates.Count;
        var currLogProbs = new double[nCurr];
        var backpointers = new List<int[]>();

        if (slices.Count == 0 || slices[^1].Candidates.Count == 0)
        {
            for (var j = 0; j < nCurr; j++)
            {
                currLogProbs[j] = candidates[j].EmissionLogProb;
            }
        }
        else
        {
            var prevSlice = slices[^1];
            var gcDist = GeoMath.HaversineMeters(
                prevSlice.ObservationLatitude, prevSlice.ObservationLongitude,
                observationLatitude, observationLongitude);

            var beta = Math.Max(2.0, parameters.BetaMeters);
            var routeCutoff = Math.Max(300.0, (gcDist * 3.5) + 120.0);

            for (var j = 0; j < nCurr; j++)
            {
                var currCand = candidates[j];
                var bestLog = NegativeInfinityFloor;

                for (var i = 0; i < prevSlice.Candidates.Count; i++)
                {
                    var prevCand = prevSlice.Candidates[i];
                    var routeDist = ComputeDirectedNetworkDistanceMeters(
                        graph, constraints, prevCand, currCand, routeCutoff);

                    double transLog;
                    if (double.IsPositiveInfinity(routeDist))
                    {
                        // Disconnected on compliant road graph -> strong penalty proportional to gap
                        transLog = -12.0 - (gcDist / beta) - Math.Log(beta);
                    }
                    else
                    {
                        var delta = Math.Abs(routeDist - gcDist);
                        transLog = -(delta / beta) - Math.Log(beta);
                    }

                    var candidateTotal = prevSlice.LogProbabilities[i] + transLog + currCand.EmissionLogProb;
                    if (candidateTotal > bestLog)
                        bestLog = candidateTotal;
                }

                currLogProbs[j] = bestLog;
            }

            // Normalize log probabilities (subtract max) inside window so log-probabilities remain numerically bounded
            var maxLP = currLogProbs.Max();
            for (var j = 0; j < nCurr; j++)
            {
                currLogProbs[j] -= maxLP;
            }
        }

        slices.Add(new ViterbiObservationSlice(
            timestampUtc,
            observationLatitude,
            observationLongitude,
            candidates,
            currLogProbs));

        if (slices.Count > Math.Max(2, parameters.ViterbiWindowSize))
        {
            slices.RemoveAt(0);
        }

        // Exact Viterbi DP decoding with backtracking across current sliding window
        var decodedPath = RunSlidingWindowViterbiDecode(graph, constraints, slices, parameters, out var finalConfidence);
        var finalSlice = slices[^1];
        var chosenIdx = decodedPath[^1];
        var chosen = finalSlice.Candidates[chosenIdx];
        var isLowConfidence = finalConfidence < parameters.LowConfidenceThreshold || chosen.PerpendicularDistanceMeters > parameters.MaxSnapDistanceMeters;

        var decodedEdgeSeq = new List<Guid>(decodedPath.Length);
        for (var t = 0; t < decodedPath.Length; t++)
        {
            decodedEdgeSeq.Add(slices[t].Candidates[decodedPath[t]].EdgeId);
        }

        return new MapMatchResult(
            true,
            chosen.EdgeId,
            chosen.ProjectedLatitude,
            chosen.ProjectedLongitude,
            chosen.PerpendicularDistanceMeters,
            Math.Round(finalConfidence, 4),
            isLowConfidence,
            "KALMAN_HMM_VITERBI",
            decodedEdgeSeq,
            new ViterbiWindowState(slices));
    }

    public MapMatchResult MatchSequence(
        RoadGraph graph,
        IReadOnlyList<(double Latitude, double Longitude, double? AccuracyMeters, double? HeadingDegrees, double? SpeedMps, DateTimeOffset TimestampUtc)> observations,
        MheRoutingConstraints constraints,
        HmmParameters? parameters = null)
    {
        parameters ??= new HmmParameters();
        if (observations.Count == 0)
        {
            return new MapMatchResult(false, null, 0, 0, double.PositiveInfinity, 0.0, true, "RAW", [], null);
        }

        ViterbiWindowState? window = null;
        MapMatchResult? last = null;

        foreach (var obs in observations)
        {
            last = MatchStep(
                graph,
                window,
                obs.Latitude,
                obs.Longitude,
                obs.AccuracyMeters,
                obs.HeadingDegrees,
                obs.SpeedMps,
                constraints,
                obs.TimestampUtc,
                parameters);
            window = last.NextWindowState;
        }

        return last!;
    }

    private static List<HmmCandidateState> SelectCandidates(
        RoadGraph graph,
        double lat,
        double lon,
        double radiusMeters,
        double? accuracyMeters,
        double? headingDegrees,
        double? speedMps,
        MheRoutingConstraints constraints,
        HmmParameters parameters)
    {
        var sigmaZ = Math.Clamp(Math.Max(parameters.SigmaZMeters, (accuracyMeters ?? 8.0) * 0.9), 4.0, 28.0);
        var logNorm = -Math.Log(sigmaZ * Math.Sqrt(2.0 * Math.PI));
        var useHeading = headingDegrees.HasValue && (!speedMps.HasValue || speedMps.Value >= 0.4);

        var list = new List<HmmCandidateState>();

        foreach (var edge in graph.Edges)
        {
            if (!graph.Nodes.TryGetValue(edge.StartNodeId, out var startNode)
                || !graph.Nodes.TryGetValue(edge.EndNodeId, out var endNode))
            {
                continue;
            }

            var proj = GeoMath.ProjectPointToSegment(lat, lon, startNode.Latitude, startNode.Longitude, endNode.Latitude, endNode.Longitude);
            if (proj.PerpendicularDistanceMeters > radiusMeters)
                continue;

            var fwdDirected = new DirectedRoadEdge(
                edge.Id, edge.FactoryId, edge.StartNodeId, edge.EndNodeId, edge.EdgeCode,
                edge.DistanceMeters, edge.RoadType, edge.IsOneWay, edge.RoadStatus,
                edge.IsRestrictedZone, edge.AllowedMheTypeCodes, edge.MaxWeightKg,
                edge.MaxHeightMeters, edge.MaxWidthMeters, edge.SpeedLimitMps);

            if (!constraints.CanTraverse(fwdDirected, startNode, endNode))
                continue;

            var fwdBearing = edge.DistanceMeters > 0.5
                ? GeoMath.ComputeBearingDegrees(startNode.Latitude, startNode.Longitude, endNode.Latitude, endNode.Longitude)
                : 0.0;

            var baseEmission = -0.5 * Math.Pow(proj.PerpendicularDistanceMeters / sigmaZ, 2.0) + logNorm;

            list.Add(BuildCandidate(edge.Id, edge.StartNodeId, edge.EndNodeId, edge.EdgeCode, proj.ProjectedLatitude, proj.ProjectedLongitude, proj.PerpendicularDistanceMeters, proj.FractionT, edge.DistanceMeters, fwdBearing, baseEmission, useHeading ? headingDegrees : null, parameters.HeadingWeightLogProb));

            if (!edge.IsOneWay)
            {
                var revDirected = new DirectedRoadEdge(
                    edge.Id, edge.FactoryId, edge.EndNodeId, edge.StartNodeId, edge.EdgeCode,
                    edge.DistanceMeters, edge.RoadType, edge.IsOneWay, edge.RoadStatus,
                    edge.IsRestrictedZone, edge.AllowedMheTypeCodes, edge.MaxWeightKg,
                    edge.MaxHeightMeters, edge.MaxWidthMeters, edge.SpeedLimitMps);

                if (constraints.CanTraverse(revDirected, endNode, startNode))
                {
                    var revBearing = (fwdBearing + 180.0) % 360.0;
                    list.Add(BuildCandidate(edge.Id, edge.EndNodeId, edge.StartNodeId, edge.EdgeCode, proj.ProjectedLatitude, proj.ProjectedLongitude, proj.PerpendicularDistanceMeters, 1.0 - proj.FractionT, edge.DistanceMeters, revBearing, baseEmission, useHeading ? headingDegrees : null, parameters.HeadingWeightLogProb));
                }
            }
        }

        // Keep top 10 candidates by emission likelihood to guarantee sub-millisecond DP decode
        if (list.Count > 10)
        {
            list.Sort((a, b) => b.EmissionLogProb.CompareTo(a.EmissionLogProb));
            list.RemoveRange(10, list.Count - 10);
        }

        return list;
    }

    private static HmmCandidateState BuildCandidate(
        Guid edgeId,
        Guid fromNodeId,
        Guid toNodeId,
        string edgeCode,
        double projLat,
        double projLon,
        double distMeters,
        double fracT,
        double edgeLen,
        double bearingDeg,
        double baseEmission,
        double? headingDeg,
        double headingWeight)
    {
        var emission = baseEmission;
        if (headingDeg.HasValue && edgeLen > 1.0 && headingWeight > 0.0)
        {
            var angleDiff = GeoMath.AngularDifferenceDegrees(headingDeg.Value, bearingDeg);
            var cosAlign = Math.Cos(angleDiff * (Math.PI / 180.0)); // +1 aligned, -1 opposite
            emission += cosAlign * headingWeight;
        }

        return new HmmCandidateState(
            edgeId, fromNodeId, toNodeId, edgeCode,
            projLat, projLon, distMeters, fracT, edgeLen, bearingDeg, emission);
    }

    private static int[] RunSlidingWindowViterbiDecode(
        RoadGraph graph,
        MheRoutingConstraints constraints,
        IReadOnlyList<ViterbiObservationSlice> slices,
        HmmParameters parameters,
        out double confidence)
    {
        var tCount = slices.Count;
        var dp = new double[tCount][];
        var backptr = new int[tCount][];

        var firstCount = slices[0].Candidates.Count;
        dp[0] = new double[firstCount];
        backptr[0] = new int[firstCount];
        for (var j = 0; j < firstCount; j++)
        {
            dp[0][j] = slices[0].Candidates[j].EmissionLogProb;
            backptr[0][j] = -1;
        }

        var beta = Math.Max(2.0, parameters.BetaMeters);

        for (var t = 1; t < tCount; t++)
        {
            var prev = slices[t - 1];
            var curr = slices[t];
            var mPrev = prev.Candidates.Count;
            var mCurr = curr.Candidates.Count;

            dp[t] = new double[mCurr];
            backptr[t] = new int[mCurr];

            var gcDist = GeoMath.HaversineMeters(
                prev.ObservationLatitude, prev.ObservationLongitude,
                curr.ObservationLatitude, curr.ObservationLongitude);
            var routeCutoff = Math.Max(300.0, (gcDist * 3.5) + 120.0);

            for (var j = 0; j < mCurr; j++)
            {
                var currCand = curr.Candidates[j];
                var bestScore = NegativeInfinityFloor;
                var bestIdx = 0;

                for (var i = 0; i < mPrev; i++)
                {
                    var prevCand = prev.Candidates[i];
                    var routeDist = ComputeDirectedNetworkDistanceMeters(
                        graph, constraints, prevCand, currCand, routeCutoff);

                    var transLog = double.IsPositiveInfinity(routeDist)
                        ? -12.0 - (gcDist / beta) - Math.Log(beta)
                        : -(Math.Abs(routeDist - gcDist) / beta) - Math.Log(beta);

                    var score = dp[t - 1][i] + transLog + currCand.EmissionLogProb;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestIdx = i;
                    }
                }

                dp[t][j] = bestScore;
                backptr[t][j] = bestIdx;
            }
        }

        // Backtrack optimal state sequence
        var lastScores = dp[tCount - 1];
        var bestFinalIdx = 0;
        var bestFinalScore = lastScores[0];
        for (var j = 1; j < lastScores.Length; j++)
        {
            if (lastScores[j] > bestFinalScore)
            {
                bestFinalScore = lastScores[j];
                bestFinalIdx = j;
            }
        }

        var path = new int[tCount];
        var cursor = bestFinalIdx;
        for (var t = tCount - 1; t >= 0; t--)
        {
            path[t] = cursor;
            cursor = backptr[t][cursor];
        }

        // Compute normalized confidence in [0, 1]: posterior share * emission proximity factor
        var chosenLast = slices[tCount - 1].Candidates[path[tCount - 1]];
        var maxS = lastScores.Max();
        var sumExp = 0.0;
        for (var j = 0; j < lastScores.Length; j++)
        {
            sumExp += Math.Exp(Math.Max(-40.0, lastScores[j] - maxS));
        }

        var posteriorShare = sumExp > 0 ? 1.0 / sumExp : 0.0;
        var distFit = Math.Exp(-chosenLast.PerpendicularDistanceMeters / Math.Max(6.0, parameters.SigmaZMeters * 1.5));
        confidence = Math.Clamp((0.55 * posteriorShare) + (0.45 * distFit), 0.0, 1.0);
        return path;
    }

    private static double ComputeDirectedNetworkDistanceMeters(
        RoadGraph graph,
        MheRoutingConstraints constraints,
        HmmCandidateState prev,
        HmmCandidateState curr,
        double maxCutoffMeters)
    {
        // Case 1: Same directed edge
        if (prev.EdgeId == curr.EdgeId && prev.FromNodeId == curr.FromNodeId && prev.ToNodeId == curr.ToNodeId)
        {
            if (curr.FractionT >= prev.FractionT - 0.02)
            {
                return Math.Max(0.0, (curr.FractionT - prev.FractionT) * curr.EdgeLengthMeters);
            }
            // Slight U-turn / jitter backward on same two-way edge vs directed penalty
            var backDist = (prev.FractionT - curr.FractionT) * curr.EdgeLengthMeters;
            return backDist <= 4.0 ? backDist : backDist + 35.0;
        }

        // Case 2: Opposite direction on same undirected edge
        if (prev.EdgeId == curr.EdgeId && prev.FromNodeId == curr.ToNodeId && prev.ToNodeId == curr.FromNodeId)
        {
            var projGap = Math.Abs((1.0 - prev.FractionT) - curr.FractionT) * curr.EdgeLengthMeters;
            return projGap + 12.0; // U-turn reversal penalty
        }

        var remPrev = (1.0 - prev.FractionT) * prev.EdgeLengthMeters;
        var entryCurr = curr.FractionT * curr.EdgeLengthMeters;
        var baseOffset = remPrev + entryCurr;

        if (prev.ToNodeId == curr.FromNodeId)
            return baseOffset;

        if (baseOffset > maxCutoffMeters)
            return double.PositiveInfinity;

        // Bounded Dijkstra from prev.ToNodeId -> curr.FromNodeId
        var remainingBudget = maxCutoffMeters - baseOffset;
        var nodePath = BoundedDijkstra(graph, constraints, prev.ToNodeId, curr.FromNodeId, remainingBudget);
        return double.IsPositiveInfinity(nodePath) ? double.PositiveInfinity : baseOffset + nodePath;
    }

    private static double BoundedDijkstra(
        RoadGraph graph,
        MheRoutingConstraints constraints,
        Guid sourceNodeId,
        Guid targetNodeId,
        double maxMeters)
    {
        if (sourceNodeId == targetNodeId)
            return 0.0;

        var dist = new Dictionary<Guid, double> { [sourceNodeId] = 0.0 };
        var pq = new PriorityQueue<Guid, double>();
        pq.Enqueue(sourceNodeId, 0.0);

        while (pq.Count > 0)
        {
            if (!pq.TryDequeue(out var u, out var d))
                break;

            if (d > dist.GetValueOrDefault(u, double.PositiveInfinity))
                continue;

            if (d > maxMeters)
                return double.PositiveInfinity;

            if (u == targetNodeId)
                return d;

            if (!graph.Adjacency.TryGetValue(u, out var neighbors))
                continue;

            foreach (var edge in neighbors)
            {
                if (!graph.Nodes.TryGetValue(edge.FromNodeId, out var fromN)
                    || !graph.Nodes.TryGetValue(edge.ToNodeId, out var toN))
                    continue;

                if (!constraints.CanTraverse(edge, fromN, toN))
                    continue;

                var alt = d + edge.DistanceMeters;
                if (alt <= maxMeters && alt < dist.GetValueOrDefault(edge.ToNodeId, double.PositiveInfinity))
                {
                    dist[edge.ToNodeId] = alt;
                    pq.Enqueue(edge.ToNodeId, alt);
                }
            }
        }

        return double.PositiveInfinity;
    }
}
