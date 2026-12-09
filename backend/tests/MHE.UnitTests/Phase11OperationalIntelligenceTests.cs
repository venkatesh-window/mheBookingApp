using MHE.Application.Modules.Analytics;

namespace MHE.UnitTests;

public sealed class Phase11OperationalIntelligenceTests
{
    [Fact]
    public void IntervalMerging_PreventsDoubleCountingAndExceeding100Percent()
    {
        var windowStart = new DateTimeOffset(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);
        var windowEnd = windowStart.AddHours(2); // 7200s window

        // Overlapping + out-of-window intervals must merge cleanly to exact covered union
        var intervals = new[]
        {
            new MheTimeInterval(windowStart.AddMinutes(-15), windowStart.AddMinutes(40)), // clips to [08:00, 08:40] = 2400s
            new MheTimeInterval(windowStart.AddMinutes(30), windowStart.AddMinutes(75)),  // merges to [08:00, 09:15] = 4500s
            new MheTimeInterval(windowStart.AddMinutes(90), windowEnd.AddMinutes(10))     // clips to [09:30, 10:00] = 1800s
        };

        var totalSeconds = OperationalIntelligenceMath.SumMergedDurationSeconds(intervals, windowStart, windowEnd);
        Assert.Equal(6300.0, totalSeconds, 3);
        Assert.True(totalSeconds <= (windowEnd - windowStart).TotalSeconds);
    }

    [Fact]
    public void WorkloadBalanceCv_DistinguishesBalancedFromImbalancedDrivers()
    {
        var (cvBal, lblBal) = OperationalIntelligenceMath.ComputeWorkloadBalance(new[] { 120.0, 118.0, 122.0 });
        Assert.Equal("BALANCED", lblBal);
        Assert.True(cvBal < 0.25);

        var (cvSkew, lblSkew) = OperationalIntelligenceMath.ComputeWorkloadBalance(new[] { 10.0, 240.0, 20.0 });
        Assert.Equal("IMBALANCED", lblSkew);
        Assert.True(cvSkew > 0.55);
    }

    [Fact]
    public void DemandForecastBacktest_ComputesMaeAndRmseAgainstNaiveBaseline_OnSeasonalPattern()
    {
        var baseHour = new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero);
        var buckets = new List<(DateTimeOffset BucketUtc, int Count)>();

        // 15 days * 24 hours with consistent daytime peak (hours 8..16 -> ~8 bookings, off-peak -> ~1)
        for (var day = 0; day < 15; day++)
        {
            for (var hr = 0; hr < 24; hr++)
            {
                var ts = baseHour.AddDays(day).AddHours(hr);
                var count = (hr is >= 8 and <= 16) ? 8 + ((day + hr) % 2) : 1;
                buckets.Add((ts, count));
            }
        }

        var nextStart = baseHour.AddDays(15);
        var (baseMae, baseRmse, modMae, modRmse, acceptable, next24) =
            OperationalIntelligenceMath.EvaluateHourlyBacktestAndForecast(buckets, nextStart, 24);

        Assert.True(acceptable);
        Assert.True(modRmse < baseRmse, $"Expected seasonal RMSE ({modRmse}) < baseline RMSE ({baseRmse})");
        Assert.True(modMae < baseMae);
        Assert.Equal(24, next24.Count);
        Assert.All(next24, p =>
        {
            Assert.True(p.PredictedBookings >= 0);
            Assert.True(p.LowerBound >= 0);
            Assert.True(p.UpperBound >= p.PredictedBookings);
        });
    }
}
