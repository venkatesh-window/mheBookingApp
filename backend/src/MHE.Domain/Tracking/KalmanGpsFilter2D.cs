using MHE.Domain.Common;

namespace MHE.Domain.Tracking;

public sealed record KalmanFilterParameters(
    double ProcessNoiseAccelMps2 = 0.85,
    double MinMeasurementStdMeters = 4.0,
    double MaxMeasurementStdMeters = 80.0,
    double InitialVelocityVariance = 4.0,
    double ResetTimeoutSeconds = 60.0,
    double MaxSpeedMps = 20.0);

public sealed record KalmanDriverState(
    double OriginLatitude,
    double OriginLongitude,
    double X,
    double Y,
    double Vx,
    double Vy,
    double[] P4x4,
    DateTimeOffset LastTimestampUtc,
    int SampleCount,
    double LastInnovationX,
    double LastInnovationY,
    int ConsecutiveManeuverCount);

public sealed record KalmanFilterResult(
    double FilteredLatitude,
    double FilteredLongitude,
    double VelocityXMps,
    double VelocityYMps,
    double EstimatedSpeedMps,
    double EstimatedHeadingDeg,
    double InnovationMeters,
    double PositionStdMeters,
    bool WasReset,
    KalmanDriverState NextState);

public interface IKalmanGpsFilter
{
    KalmanFilterResult Step(
        KalmanDriverState? previousState,
        double rawLatitude,
        double rawLongitude,
        double? accuracyMeters,
        double? speedMps,
        double? headingDeg,
        DateTimeOffset timestampUtc,
        KalmanFilterParameters? parameters = null);
}

/// <summary>
/// 4-state constant-velocity 2D Kalman Filter (x, y, vx, vy in local tangent-plane meters)
/// with Joseph-form covariance update and adaptive maneuver gating to reject single noisy
/// multipath spikes while adapting smoothly to true route turns.
/// </summary>
public sealed class KalmanGpsFilter2D : IKalmanGpsFilter
{
    public KalmanFilterResult Step(
        KalmanDriverState? previousState,
        double rawLatitude,
        double rawLongitude,
        double? accuracyMeters,
        double? speedMps,
        double? headingDeg,
        DateTimeOffset timestampUtc,
        KalmanFilterParameters? parameters = null)
    {
        parameters ??= new KalmanFilterParameters();
        var measStd = Math.Clamp(
            accuracyMeters ?? 8.0,
            Math.Max(1.0, parameters.MinMeasurementStdMeters),
            Math.Max(parameters.MinMeasurementStdMeters, parameters.MaxMeasurementStdMeters));
        var rVar = measStd * measStd;

        var dtSeconds = previousState is null
            ? 0.0
            : (timestampUtc - previousState.LastTimestampUtc).TotalSeconds;

        if (previousState is null || dtSeconds > parameters.ResetTimeoutSeconds || dtSeconds <= 0.0)
        {
            var initVx = 0.0;
            var initVy = 0.0;
            if (speedMps.HasValue && headingDeg.HasValue && double.IsFinite(speedMps.Value) && double.IsFinite(headingDeg.Value))
            {
                var clampedSpeed = Math.Clamp(speedMps.Value, 0.0, parameters.MaxSpeedMps);
                var hdgRad = headingDeg.Value * (Math.PI / 180.0);
                initVx = clampedSpeed * Math.Sin(hdgRad);
                initVy = clampedSpeed * Math.Cos(hdgRad);
            }

            var pInit = new double[16];
            pInit[0] = rVar;
            pInit[5] = rVar;
            pInit[10] = parameters.InitialVelocityVariance;
            pInit[15] = parameters.InitialVelocityVariance;

            var initState = new KalmanDriverState(
                rawLatitude,
                rawLongitude,
                0.0,
                0.0,
                initVx,
                initVy,
                pInit,
                timestampUtc,
                1,
                0.0,
                0.0,
                0);

            var initSpeed = double.Hypot(initVx, initVy);
            var initHeading = initSpeed >= 0.25 ? ComputeHeadingDeg(initVx, initVy) : (headingDeg ?? 0.0);

            return new KalmanFilterResult(
                rawLatitude,
                rawLongitude,
                initVx,
                initVy,
                initSpeed,
                initHeading,
                0.0,
                measStd,
                WasReset: true,
                initState);
        }

        // Convert raw lat/lon into tangent-plane metric coordinates anchored at filter origin
        var (zx, zy) = GeoMath.ToLocalMeters(rawLatitude, rawLongitude, previousState.OriginLatitude, previousState.OriginLongitude);

        // State predict: x_k|k-1 = F * x_{k-1}
        var dt = Math.Clamp(dtSeconds, 0.05, parameters.ResetTimeoutSeconds);
        var xPred = previousState.X + (previousState.Vx * dt);
        var yPred = previousState.Y + (previousState.Vy * dt);
        var vxPred = previousState.Vx;
        var vyPred = previousState.Vy;

        // Innovation against predicted position
        var innovX = zx - xPred;
        var innovY = zy - yPred;
        var innovMeters = double.Hypot(innovX, innovY);

        // Process noise Q(dt) = sigma_a^2 * G * G^T
        var qBase = parameters.ProcessNoiseAccelMps2 * parameters.ProcessNoiseAccelMps2;

        // Track repeated large directional innovations (genuine turn/maneuver vs single random spike)
        var alignedWithPrev = ((innovX * previousState.LastInnovationX) + (innovY * previousState.LastInnovationY)) > 0.0;
        var pPrev = previousState.P4x4;
        var sPredDiag = Math.Max(4.0, (pPrev[0] + pPrev[5]) * 0.5) + rVar;
        var normInnovSq = (innovMeters * innovMeters) / sPredDiag;

        var maneuverCount = (normInnovSq > 6.0 && alignedWithPrev)
            ? previousState.ConsecutiveManeuverCount + 1
            : (normInnovSq > 9.0 ? 1 : 0);

        // Adaptive maneuver inflation when two or more consecutive observations confirm real path shift,
        // whereas a single large spike keeps high measurement variance attenuation.
        var effectiveRVar = rVar;
        var adaptiveFactor = 1.0;
        if (maneuverCount >= 2)
        {
            adaptiveFactor = Math.Clamp(normInnovSq * 0.65, 2.0, 36.0);
        }
        else if (normInnovSq > 20.0 && previousState.SampleCount >= 2)
        {
            // Single extreme outlier spike attenuation
            effectiveRVar *= Math.Min(9.0, normInnovSq / 12.0);
        }

        var dt2 = dt * dt;
        var dt3 = dt2 * dt;
        var dt4 = dt2 * dt2;
        var qEff = qBase * adaptiveFactor;
        var qPos = 0.25 * dt4 * qEff;
        var qPosVel = 0.5 * dt3 * qEff;
        var qVel = dt2 * qEff;

        // Covariance predict: P_k|k-1 = F * P * F^T + Q
        var pPred = MultiplyFPFtPlusQ(pPrev, dt, adaptiveFactor, qPos, qPosVel, qVel);

        // Innovation covariance S = H * P_pred * H^T + R  (H = [[1,0,0,0],[0,1,0,0]])
        var s00 = pPred[0] + effectiveRVar;
        var s01 = pPred[1];
        var s10 = pPred[4];
        var s11 = pPred[5] + effectiveRVar;

        var det = (s00 * s11) - (s01 * s10);
        if (Math.Abs(det) < 1e-9) det = 1e-9;
        var invDet = 1.0 / det;
        var invS00 = s11 * invDet;
        var invS01 = -s01 * invDet;
        var invS10 = -s10 * invDet;
        var invS11 = s00 * invDet;

        // Kalman Gain K = P_pred * H^T * S^-1  (4x2 matrix flattened)
        var k = new double[8];
        for (var row = 0; row < 4; row++)
        {
            var pR0 = pPred[(row * 4) + 0];
            var pR1 = pPred[(row * 4) + 1];
            k[(row * 2) + 0] = (pR0 * invS00) + (pR1 * invS10);
            k[(row * 2) + 1] = (pR0 * invS01) + (pR1 * invS11);
        }

        // State update x_k = x_pred + K * y
        var xUpd = xPred + (k[0] * innovX) + (k[1] * innovY);
        var yUpd = yPred + (k[2] * innovX) + (k[3] * innovY);
        var vxUpd = vxPred + (k[4] * innovX) + (k[5] * innovY);
        var vyUpd = vyPred + (k[6] * innovX) + (k[7] * innovY);

        // Clamp unrealistic velocity spikes
        var spdUpd = double.Hypot(vxUpd, vyUpd);
        if (spdUpd > parameters.MaxSpeedMps && spdUpd > 0.0)
        {
            var scale = parameters.MaxSpeedMps / spdUpd;
            vxUpd *= scale;
            vyUpd *= scale;
            spdUpd = parameters.MaxSpeedMps;
        }

        // Joseph-form covariance update: P = (I - K H) P_pred (I - K H)^T + K R K^T
        var pUpd = JosephCovarianceUpdate(pPred, k, effectiveRVar);

        var (filtLat, filtLon) = GeoMath.FromLocalMeters(
            xUpd, yUpd, previousState.OriginLatitude, previousState.OriginLongitude);

        var posStd = Math.Sqrt(Math.Max(0.5, (pUpd[0] + pUpd[5]) * 0.5));
        var estHdg = spdUpd >= 0.25 ? ComputeHeadingDeg(vxUpd, vyUpd) : (headingDeg ?? 0.0);

        var nextState = new KalmanDriverState(
            previousState.OriginLatitude,
            previousState.OriginLongitude,
            xUpd,
            yUpd,
            vxUpd,
            vyUpd,
            pUpd,
            timestampUtc,
            previousState.SampleCount + 1,
            innovX,
            innovY,
            maneuverCount);

        return new KalmanFilterResult(
            filtLat,
            filtLon,
            vxUpd,
            vyUpd,
            spdUpd,
            estHdg,
            innovMeters,
            posStd,
            WasReset: false,
            nextState);
    }

    private static double[] MultiplyFPFtPlusQ(
        double[] p,
        double dt,
        double covInflation,
        double qPos,
        double qPosVel,
        double qVel)
    {
        // F = [[1,0,dt,0],[0,1,0,dt],[0,0,1,0],[0,0,0,1]]
        // First compute FP
        var fp = new double[16];
        for (var col = 0; col < 4; col++)
        {
            fp[(0 * 4) + col] = (p[(0 * 4) + col] + (dt * p[(2 * 4) + col])) * covInflation;
            fp[(1 * 4) + col] = (p[(1 * 4) + col] + (dt * p[(3 * 4) + col])) * covInflation;
            fp[(2 * 4) + col] = p[(2 * 4) + col] * covInflation;
            fp[(3 * 4) + col] = p[(3 * 4) + col] * covInflation;
        }

        // Then (FP) * F^T + Q
        var res = new double[16];
        for (var row = 0; row < 4; row++)
        {
            res[(row * 4) + 0] = fp[(row * 4) + 0] + (fp[(row * 4) + 2] * dt);
            res[(row * 4) + 1] = fp[(row * 4) + 1] + (fp[(row * 4) + 3] * dt);
            res[(row * 4) + 2] = fp[(row * 4) + 2];
            res[(row * 4) + 3] = fp[(row * 4) + 3];
        }

        res[0] += qPos;
        res[2] += qPosVel;
        res[5] += qPos;
        res[7] += qPosVel;
        res[8] += qPosVel;
        res[10] += qVel;
        res[13] += qPosVel;
        res[15] += qVel;
        return res;
    }

    private static double[] JosephCovarianceUpdate(double[] pPred, double[] k, double rVar)
    {
        // A = I - K*H
        var a = new double[16];
        for (var r = 0; r < 4; r++)
        {
            a[(r * 4) + r] = 1.0;
            a[(r * 4) + 0] -= k[(r * 2) + 0];
            a[(r * 4) + 1] -= k[(r * 2) + 1];
        }

        // T = A * P_pred
        var t = new double[16];
        for (var r = 0; r < 4; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                t[(r * 4) + c] =
                    (a[(r * 4) + 0] * pPred[c]) +
                    (a[(r * 4) + 1] * pPred[4 + c]) +
                    (a[(r * 4) + 2] * pPred[8 + c]) +
                    (a[(r * 4) + 3] * pPred[12 + c]);
            }
        }

        // P = T * A^T + K * (rVar * I2) * K^T
        var res = new double[16];
        for (var r = 0; r < 4; r++)
        {
            for (var c = 0; c < 4; c++)
            {
                var tat =
                    (t[(r * 4) + 0] * a[(c * 4) + 0]) +
                    (t[(r * 4) + 1] * a[(c * 4) + 1]) +
                    (t[(r * 4) + 2] * a[(c * 4) + 2]) +
                    (t[(r * 4) + 3] * a[(c * 4) + 3]);

                var krkt = rVar * ((k[(r * 2) + 0] * k[(c * 2) + 0]) + (k[(r * 2) + 1] * k[(c * 2) + 1]));
                res[(r * 4) + c] = tat + krkt;
            }
        }

        // Symmetrize cleanly against floating-point drift
        for (var r = 0; r < 4; r++)
        {
            for (var c = r + 1; c < 4; c++)
            {
                var avg = 0.5 * (res[(r * 4) + c] + res[(c * 4) + r]);
                res[(r * 4) + c] = avg;
                res[(c * 4) + r] = avg;
            }
        }

        return res;
    }

    private static double ComputeHeadingDeg(double vx, double vy)
    {
        var rad = Math.Atan2(vx, vy);
        return ((rad * (180.0 / Math.PI)) + 360.0) % 360.0;
    }
}
