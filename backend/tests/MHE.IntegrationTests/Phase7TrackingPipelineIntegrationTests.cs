using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MHE.Application.DTOs;
using MHE.Application.Modules.Dispatch;
using MHE.Domain.Common;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase7TrackingPipelineIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase7TrackingPipelineIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    [Fact]
    public async Task LivePipeline_PreservesRawGps_SmoothsAndMapMatches_SuppressesSingleSpike_AndStreamsConfidence()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "0",
                ["Tracking:EnableKalmanFilter"] = "true",
                ["Tracking:EnableHmmViterbiMapMatching"] = "true"
            });
        using var admin = api.CreateAdminClient();

        var fac = new Factory
        {
            Code = $"P7_{Guid.NewGuid():N}"[..16],
            Name = "Phase 7 Kalman-HMM Plant",
            CenterLatitude = 22.0010,
            CenterLongitude = 72.0005,
            GeofenceRadiusMeters = 2500,
            DispatchConfig = new FactoryDispatchConfig
            {
                InitialRadiusMeters = 300,
                MaxRadiusMeters = 1200,
                RouteDeviationThresholdMeters = 25.0,
                RouteDeviationConsecutivePoints = 3
            }
        };

        var mheType = new MheType { FactoryId = fac.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 500, MaxCapacityKg = 3000, DefaultSpeedMps = 4.0 };
        var asset = new MheAsset { FactoryId = fac.Id, MheTypeId = mheType.Id, AssetNumber = $"MHE-P7-{Guid.NewGuid():N}"[..15], CapacityKg = 3000 };
        var locPickup = new FactoryLocation { FactoryId = fac.Id, Code = "P7_PICK", Name = "Bay North", Latitude = 22.0020, Longitude = 72.0000 };
        var locDrop = new FactoryLocation { FactoryId = fac.Id, Code = "P7_DROP", Name = "Bay East", Latitude = 22.0020, Longitude = 72.0015 };

        var n1 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN1", Name = "South", Latitude = 22.0000, Longitude = 72.0000 };
        var n2 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN2", Name = "Mid", Latitude = 22.0010, Longitude = 72.0000 };
        var n3 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN3", Name = "Pickup", Latitude = 22.0020, Longitude = 72.0000 };
        var n4 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN4", Name = "Drop", Latitude = 22.0020, Longitude = 72.0015 };
        var e12 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "E12", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e23 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n2.Id, EndNodeId = n3.Id, EdgeCode = "E23", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e34 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n3.Id, EndNodeId = n4.Id, EdgeCode = "E34", DistanceMeters = 154.0, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };

        var drv = new Driver { DriverCode = $"P7D_{Guid.NewGuid():N}"[..16], DisplayName = "Kalman Operator", BadgeNumber = "P71" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(locPickup, locDrop);
            db.FactoryRoadNodes.AddRange(n1, n2, n3, n4);
            db.FactoryRoadEdges.AddRange(e12, e23, e34);
            db.Drivers.Add(drv);
            await db.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { FactoryId = fac.Id, DriverId = drv.Id, IsActive = true });
            db.DriverQualifications.Add(new DriverQualification { FactoryId = fac.Id, DriverId = drv.Id, MheTypeId = mheType.Id, CertificationCode = "P7C", ValidFrom = now.AddDays(-2), IsActive = true });
            db.DriverAvailabilities.Add(new DriverAvailability
            {
                FactoryId = fac.Id,
                DriverId = drv.Id,
                Status = DriverAvailabilityStatus.Available,
                IsOnline = true,
                CurrentLatitude = n1.Latitude,
                CurrentLongitude = n1.Longitude,
                LastLocationAt = now,
                LastHeartbeatAt = now
            });
            await db.SaveChangesAsync();
        });

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-P7", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.Id, "TAB-P7", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var userClient = api.CreateContextClient(userToken);
        using var drvClient = api.CreateContextClient(drvToken);

        var receivedUpdates = new List<DriverLocationUpdatedDto>();
        await using var userHub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress!, "/hubs/booking"), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(userToken);
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            })
            .Build();
        userHub.On<DriverLocationUpdatedDto>("DriverLocationUpdated", loc => { lock (receivedUpdates) receivedUpdates.Add(loc); });
        await userHub.StartAsync();

        var created = (await (await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 2000m, "IMMEDIATE", null, 25, "BAY-7",
            new BookingLocationInputDto(locPickup.Id, locPickup.Name, locPickup.Latitude, locPickup.Longitude),
            new BookingLocationInputDto(locDrop.Id, locDrop.Name, locDrop.Latitude, locDrop.Longitude),
            null))).Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        await userHub.InvokeAsync("SubscribeBooking", created.BookingId);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>().ProcessImmediateSweepAsync(created.BookingId);
        }
        var acceptResp = await drvClient.PostAsync($"/api/v1/driver/bookings/{created.BookingId}/accept", null);
        acceptResp.EnsureSuccessStatusCode();

        // Feed 4 noisy observations moving North along edge E12 (~12m lateral jitter), then 1 single 30m lateral outlier spike, then back onto corridor
        var tBase = DateTimeOffset.UtcNow.AddSeconds(-10);
        var points = new List<RecordLocationRequestDto>();
        for (var i = 0; i < 4; i++)
        {
            var (lat, lon) = GeoMath.FromLocalMeters(i % 2 == 0 ? 11.0 : -11.0, 20.0 + (i * 15.0), n1.Latitude, n1.Longitude);
            points.Add(new RecordLocationRequestDto(Guid.NewGuid(), created.BookingId, lat, lon, 9.0, 3.5, 0.0, tBase.AddSeconds(i * 2)));
        }

        // Single multipath spike (+30m east) should be Kalman-damped so it does NOT deviate falsely & keeps E12 match
        var (spkLat, spkLon) = GeoMath.FromLocalMeters(30.0, 75.0, n1.Latitude, n1.Longitude);
        var spikePt = new RecordLocationRequestDto(Guid.NewGuid(), created.BookingId, spkLat, spkLon, 10.0, 3.5, 0.0, tBase.AddSeconds(8));
        points.Add(spikePt);

        var batchResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location/batch", new BatchLocationSyncRequestDto(points));
        batchResp.EnsureSuccessStatusCode();
        var ack = await batchResp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts);
        Assert.Equal(5, ack!.AcceptedCount);

        await Task.Delay(250);

        // Verify PostgreSQL retained exact Raw coordinates separately alongside Kalman-filtered and HMM-Viterbi matched coordinates
        await api.WithDbAsync(async db =>
        {
            var rows = await db.DriverLocations.IgnoreQueryFilters()
                .Where(l => l.BookingId == created.BookingId)
                .OrderBy(l => l.ClientTimestampUtc)
                .ToListAsync();

            Assert.Equal(5, rows.Count);
            var spikeRow = rows.Last();
            Assert.Equal(spikePt.Latitude, spikeRow.RawLatitude, 6);
            Assert.Equal(spikePt.Longitude, spikeRow.RawLongitude, 6);
            Assert.NotNull(spikeRow.FilteredLatitude);
            Assert.NotNull(spikeRow.FilteredLongitude);
            Assert.NotNull(spikeRow.MatchedLatitude);
            Assert.NotNull(spikeRow.MatchedLongitude);
            Assert.Equal(e12.Id, spikeRow.MatchedEdgeId);
            Assert.Equal("KALMAN_HMM_VITERBI", spikeRow.ProcessingMode);
            Assert.InRange(spikeRow.MapMatchConfidence!.Value, 0.1, 1.0);
            Assert.NotNull(spikeRow.PipelineLatencyMs);

            // Matched coordinate must sit strictly on E12 longitude corridor (~72.0000), smoother than noisy raw +30m spike
            var rawErrToCorridor = GeoMath.HaversineMeters(spikeRow.RawLatitude, spikeRow.RawLongitude, spikeRow.RawLatitude, n1.Longitude);
            var matchedErrToCorridor = GeoMath.HaversineMeters(spikeRow.MatchedLatitude!.Value, spikeRow.MatchedLongitude!.Value, spikeRow.MatchedLatitude!.Value, n1.Longitude);
            Assert.True(rawErrToCorridor > 25.0);
            Assert.True(matchedErrToCorridor < 1.0);

            var devs = await db.RouteDeviationEvents.IgnoreQueryFilters().Where(d => d.BookingId == created.BookingId).ToListAsync();
            Assert.Empty(devs); // Single noisy spike did NOT falsely confirm deviation!
        });

        // Verify Snapshot, History, and SignalR broadcast include both raw & processed positions and confidence
        var snap = await userClient.GetFromJsonAsync<TrackingSnapshotDto>($"/api/v1/tracking/bookings/{created.BookingId}/latest", JsonOpts);
        Assert.NotNull(snap);
        Assert.Equal("KALMAN_HMM_VITERBI", snap!.ProcessingMode);
        Assert.NotNull(snap.RawLatitude);
        Assert.NotNull(snap.FilteredLatitude);
        Assert.NotNull(snap.MatchedLatitude);
        Assert.NotNull(snap.MapMatchConfidence);

        lock (receivedUpdates)
        {
            Assert.NotEmpty(receivedUpdates);
            var lastEvt = receivedUpdates.Last();
            Assert.Equal("KALMAN_HMM_VITERBI", lastEvt.ProcessingMode);
            Assert.NotNull(lastEvt.RawLatitude);
            Assert.NotNull(lastEvt.MatchedLatitude);
            Assert.NotNull(lastEvt.MapMatchConfidence);
        }
    }
}
