using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MHE.Application.DTOs;
using MHE.Application.Modules.Analytics;
using MHE.Domain.Entities;
using MHE.Domain.Enums;
using MHE.Infrastructure.Persistence;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase11OperationalIntelligenceTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase11OperationalIntelligenceTests(PostgresTestClusterFixture pg) => _pg = pg;

    [Fact]
    public async Task IntelligenceReport_DataQualityFiltering_AdvisoryApproval_And_GatedForecast_WorkAgainstPostgres()
    {
        await using var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        var facCode = $"P11_{Guid.NewGuid():N}"[..16];
        var factory = (await (await admin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            facCode, "Phase 11 Analytics Plant", "UTC", 28.501, 77.201, 2000))).Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        var mheType = (await (await admin.PostAsJsonAsync($"/api/v1/admin/mhe/types?factoryId={factory.Id}",
            new UpsertMheTypeRequestDto("FL_P11", "Forklift P11", "5T", 500, 5000, 2.8))).Content.ReadFromJsonAsync<AdminMheTypeDto>(JsonOpts))!;

        var asset1 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/mhe/assets?factoryId={factory.Id}",
            new UpsertMheAssetRequestDto(mheType.Id, "FL-1101", 5000m))).Content.ReadFromJsonAsync<AdminMheAssetDto>(JsonOpts))!;
        var asset2 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/mhe/assets?factoryId={factory.Id}",
            new UpsertMheAssetRequestDto(mheType.Id, "FL-1102", 5000m))).Content.ReadFromJsonAsync<AdminMheAssetDto>(JsonOpts))!;

        var drv1 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/drivers?factoryId={factory.Id}",
            new UpsertDriverRequestDto("DRV-1101", "Operator A", "B-1101", true))).Content.ReadFromJsonAsync<AdminDriverDto>(JsonOpts))!;
        var drv2 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/drivers?factoryId={factory.Id}",
            new UpsertDriverRequestDto("DRV-1102", "Operator B", "B-1102", true))).Content.ReadFromJsonAsync<AdminDriverDto>(JsonOpts))!;

        var edgeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        await api.WithDbAsync(async db =>
        {
            var n1 = new FactoryRoadNode { FactoryId = factory.Id, NodeCode = "P11_N1", Name = "N1", Latitude = 28.5010, Longitude = 77.2010 };
            var n2 = new FactoryRoadNode { FactoryId = factory.Id, NodeCode = "P11_N2", Name = "N2", Latitude = 28.5020, Longitude = 77.2010 };
            db.FactoryRoadNodes.AddRange(n1, n2);
            db.FactoryRoadEdges.Add(new FactoryRoadEdge
            {
                Id = edgeId,
                FactoryId = factory.Id,
                StartNodeId = n1.Id,
                EndNodeId = n2.Id,
                EdgeCode = "E_P11_AISLE",
                DistanceMeters = 111.0,
                RoadType = RoadType.MainAisle,
                RoadStatus = RoadStatus.Open
            });

            // Completed booking with route + clean & corrupt GPS
            var bComp = new Booking
            {
                BookingReference = $"P11-COMP-{Guid.NewGuid():N}"[..16],
                FactoryId = factory.Id,
                MheTypeId = mheType.Id,
                AllocatedMheAssetId = asset1.Id,
                AssignedDriverId = drv1.DriverId,
                RequestedStationLabel = "BAY-1",
                Status = BookingStatus.Completed,
                DispatchAttemptNumber = 2,
                DispatchStartedAt = now.AddMinutes(-35),
                AcceptedAt = now.AddMinutes(-34),
                PickupVerifiedAt = now.AddMinutes(-28),
                CompletedAt = now.AddMinutes(-15),
                CreatedAt = now.AddMinutes(-36),
                UpdatedAt = now.AddMinutes(-15)
            };
            bComp.Locations.Add(new BookingLocation { FactoryId = factory.Id, Role = BookingLocationRole.Pickup, Label = "ZONE_ALPHA", Latitude = 28.501, Longitude = 77.201 });
            bComp.Locations.Add(new BookingLocation { FactoryId = factory.Id, Role = BookingLocationRole.Drop, Label = "DOCK_OMEGA", Latitude = 28.502, Longitude = 77.201 });
            db.Bookings.Add(bComp);

            db.BookingAssignments.Add(new BookingAssignment
            {
                FactoryId = factory.Id,
                BookingId = bComp.Id,
                DriverId = drv1.DriverId,
                MheAssetId = asset1.Id,
                AssignmentStatus = AssignmentStatus.Completed,
                AssignedAt = now.AddMinutes(-34),
                ReleasedAt = now.AddMinutes(-15)
            });

            db.Routes.Add(new Route
            {
                FactoryId = factory.Id,
                BookingId = bComp.Id,
                LegType = RouteLegType.LegToDestination,
                IsActive = true,
                TotalDistanceMeters = 111.0,
                EstimatedDurationSeconds = 40.0
            });

            // 2 clean GPS samples ~111m apart + 1 corrupt accuracy sample (300m) + 1 teleport spike
            db.DriverLocations.AddRange(
                new DriverLocation { FactoryId = factory.Id, DriverId = drv1.DriverId, BookingId = bComp.Id, RawLatitude = 28.5010, RawLongitude = 77.2010, AccuracyMeters = 5.0, MapMatchConfidence = 0.92, ClientTimestampUtc = now.AddMinutes(-28), ReceivedAtUtc = now.AddMinutes(-28) },
                new DriverLocation { FactoryId = factory.Id, DriverId = drv1.DriverId, BookingId = bComp.Id, RawLatitude = 28.5090, RawLongitude = 77.2010, AccuracyMeters = 350.0, MapMatchConfidence = 0.90, ClientTimestampUtc = now.AddMinutes(-27), ReceivedAtUtc = now.AddMinutes(-27) },
                new DriverLocation { FactoryId = factory.Id, DriverId = drv1.DriverId, BookingId = bComp.Id, RawLatitude = 28.5300, RawLongitude = 77.2010, AccuracyMeters = 6.0, MapMatchConfidence = 0.95, ClientTimestampUtc = now.AddMinutes(-26).AddSeconds(-55), ReceivedAtUtc = now.AddMinutes(-26) },
                new DriverLocation { FactoryId = factory.Id, DriverId = drv1.DriverId, BookingId = bComp.Id, RawLatitude = 28.5020, RawLongitude = 77.2010, AccuracyMeters = 4.0, MapMatchConfidence = 0.96, ClientTimestampUtc = now.AddMinutes(-24), ReceivedAtUtc = now.AddMinutes(-24) });

            // Deviation hotspot (3 events on E_P11_AISLE)
            for (var i = 0; i < 3; i++)
            {
                db.RouteDeviationEvents.Add(new RouteDeviationEvent
                {
                    FactoryId = factory.Id,
                    BookingId = bComp.Id,
                    DriverId = drv1.DriverId,
                    EventType = RouteDeviationEventType.OffRoute,
                    DeviationDistanceMeters = 40.0,
                    Latitude = 28.5015,
                    Longitude = 77.2015,
                    MatchedEdgeId = edgeId,
                    DetectedAt = now.AddMinutes(-26 + i)
                });
            }

            // Cancelled booking & DriverNotFound bookings (cancelled MUST be excluded from dispatch stats!)
            db.Bookings.Add(new Booking
            {
                BookingReference = $"P11-CANC-{Guid.NewGuid():N}"[..16],
                FactoryId = factory.Id,
                MheTypeId = mheType.Id,
                RequestedStationLabel = "BAY-2",
                Status = BookingStatus.Cancelled,
                CreatedAt = now.AddMinutes(-20),
                UpdatedAt = now.AddMinutes(-19)
            });

            for (var i = 0; i < 2; i++)
            {
                db.Bookings.Add(new Booking
                {
                    BookingReference = $"P11-NDF{i}-{Guid.NewGuid():N}"[..16],
                    FactoryId = factory.Id,
                    MheTypeId = mheType.Id,
                    RequestedStationLabel = "BAY-3",
                    Status = BookingStatus.DriverNotFound,
                    DispatchAttemptNumber = 3,
                    DispatchStartedAt = now.AddMinutes(-18),
                    CreatedAt = now.AddMinutes(-19),
                    UpdatedAt = now.AddMinutes(-15)
                });
            }

            await db.SaveChangesAsync();
        });

        // 1. Operational Intelligence endpoint + query latency benchmark
        var sw = Stopwatch.StartNew();
        var intel = await admin.GetFromJsonAsync<OperationalIntelligenceReportDto>(
            $"/api/v1/admin/analytics/intelligence?factoryId={factory.Id}&fromUtc={Uri.EscapeDataString(now.AddHours(-2).ToString("O"))}&toUtc={Uri.EscapeDataString(now.ToString("O"))}",
            JsonOpts);
        sw.Stop();
        Assert.NotNull(intel);
        Assert.True(sw.ElapsedMilliseconds < 5000);

        Assert.Equal(1, intel!.DataQuality.CancelledBookingsExcluded);
        Assert.Equal(1, intel.DataQuality.CorruptAccuracyGpsExcluded);
        Assert.Equal(1, intel.DataQuality.TeleportGpsSegmentsExcluded);
        Assert.Equal(3, intel.DispatchEfficiency.TotalBookingsConsidered);
        Assert.InRange(intel.Utilization.FleetUtilizationPercent, 0.0, 100.0);
        Assert.Equal(1, intel.RouteAnalytics.AnalyzedTrips);
        Assert.True(intel.RouteAnalytics.ActualCleanDistanceMeters < 200.0); // Teleport & corrupt 350m spike excluded!
        Assert.Contains(intel.RouteAnalytics.DeviationHotspots, h => h.EdgeCode == "E_P11_AISLE" && h.DeviationCount == 3);
        Assert.Contains(intel.Recommendations, r => r.RecommendationCode == "CORRIDOR_CONGESTION_OR_OBSTRUCTION");
        Assert.Contains(intel.Recommendations, r => r.RecommendationCode == "STAFFING_PEAK_GAP");

        // 2. Gated Forecast: with only < 7 days of data, MUST return INSUFFICIENT_HISTORICAL_DATA without fake points
        var insufForecast = await admin.GetFromJsonAsync<DemandForecastReportDto>(
            $"/api/v1/admin/analytics/forecast?factoryId={factory.Id}", JsonOpts);
        Assert.Equal("INSUFFICIENT_HISTORICAL_DATA", insufForecast!.Status);
        Assert.Empty(insufForecast.Forecast);

        // 3. Seed 12 days of historical seasonal hourly data -> forecast evaluates chronological backtest cleanly!
        await api.WithDbAsync(async db =>
        {
            for (var d = 1; d <= 12; d++)
            {
                for (var h = 8; h <= 12; h += 2)
                {
                    var ts = now.AddDays(-d).Date.AddHours(h);
                    var count = h == 10 ? 4 : 1;
                    for (var c = 0; c < count; c++)
                    {
                        db.Bookings.Add(new Booking
                        {
                            BookingReference = $"P11H-{d:D2}{h:D2}{c}-{Guid.NewGuid():N}"[..18],
                            FactoryId = factory.Id,
                            MheTypeId = mheType.Id,
                            RequestedStationLabel = "ZONE_ALPHA",
                            Status = BookingStatus.Completed,
                            CreatedAt = new DateTimeOffset(ts, TimeSpan.Zero),
                            UpdatedAt = new DateTimeOffset(ts, TimeSpan.Zero)
                        });
                    }
                }
            }
            await db.SaveChangesAsync();
        });

        var readyForecast = await admin.GetFromJsonAsync<DemandForecastReportDto>(
            $"/api/v1/admin/analytics/forecast?factoryId={factory.Id}&historyDays=30&horizonHours=24", JsonOpts);
        Assert.NotEqual("INSUFFICIENT_HISTORICAL_DATA", readyForecast!.Status);
        Assert.True(readyForecast.BaselineMae.HasValue && readyForecast.SeasonalMae.HasValue);
        Assert.True(readyForecast.HoldoutBuckets >= 1);

        // 4. Advisory apply endpoint requires operator permission (ReadOnlyAuditor rejected 403, Operator succeeds 200)
        var auditorToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new { factoryId = factory.Id, contextType = "FACTORY_ADMIN", deviceOrStationCode = "AUD-11", adminRole = "READ_ONLY_AUDITOR" }))
            .Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var auditorClient = api.CreateContextClient(auditorToken);
        var auditReject = await auditorClient.PostAsJsonAsync(
            $"/api/v1/admin/analytics/dispatch-advisories/apply?factoryId={factory.Id}",
            new ApplyDispatchAdvisoryRequestDto("WIDEN_INITIAL_RADIUS", 200, 13, "Try advisory"));
        Assert.Equal(HttpStatusCode.Forbidden, auditReject.StatusCode);

        var applyOk = await admin.PostAsJsonAsync(
            $"/api/v1/admin/analytics/dispatch-advisories/apply?factoryId={factory.Id}",
            new ApplyDispatchAdvisoryRequestDto("WIDEN_INITIAL_RADIUS", 200, 12, "Approved in ops review"));
        applyOk.EnsureSuccessStatusCode();
        var updatedCfg = await applyOk.Content.ReadFromJsonAsync<FactoryDispatchConfigDto>(JsonOpts);
        Assert.Equal(200, updatedCfg!.InitialRadiusMeters);
        Assert.Equal(12, updatedCfg.ExpansionIntervalSeconds);
    }
}
