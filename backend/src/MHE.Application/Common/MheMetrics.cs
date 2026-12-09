using System.Diagnostics.Metrics;

namespace MHE.Application.Common;

public static class MheMetrics
{
    public static readonly Meter Meter = new("MHE.Platform", "1.0.0");

    public static readonly Counter<long> BookingsCreated =
        Meter.CreateCounter<long>("mhe.bookings.created", description: "Total bookings created");

    public static readonly Counter<long> BookingsCompleted =
        Meter.CreateCounter<long>("mhe.bookings.completed", description: "Total bookings completed");

    public static readonly Counter<long> PickupOtpLockouts =
        Meter.CreateCounter<long>("mhe.security.otp_lockouts", description: "Total OTP brute-force lockouts");

    public static readonly Counter<long> RouteDeviations =
        Meter.CreateCounter<long>("mhe.tracking.route_deviations", description: "Total confirmed route deviations");

    public static readonly Counter<long> GpsPointsProcessed =
        Meter.CreateCounter<long>("mhe.tracking.gps_points_processed", description: "Total GPS points processed through Kalman+HMM pipeline");

    public static readonly Histogram<double> GpsPipelineLatencyMs =
        Meter.CreateHistogram<double>("mhe.tracking.pipeline_latency_ms", unit: "ms", description: "Kalman + HMM-Viterbi pipeline execution latency in ms");

    public static readonly Counter<long> OperationalAlertsRaised =
        Meter.CreateCounter<long>("mhe.operations.alerts_raised", description: "Operational alerts raised or incremented");
}
