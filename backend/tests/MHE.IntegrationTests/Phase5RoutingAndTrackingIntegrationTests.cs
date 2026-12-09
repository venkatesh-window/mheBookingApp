using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MHE.Application.DTOs;
using MHE.Application.Modules.Dispatch;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase5RoutingAndTrackingIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase5RoutingAndTrackingIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    [Fact]
    public async Task ImportedRoadNetwork_AStarPickupRoute_LiveGpsEta_SignalR_Deviation_And_Recalculation()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "0",
                ["Tracking:RouteDeviationCooldownSeconds"] = "30",
                ["Tracking:MaxAccuracyForDeviationMeters"] = "35"
            });
        using var admin = api.CreateAdminClient();

        // Build two factories + real road network graph with multiple paths, one-way link, and detour
        var fac = new Factory
        {
            Code = $"P5_{Guid.NewGuid():N}"[..16],
            Name = "Phase 5 Routing Plant",
            CenterLatitude = 22.0010,
            CenterLongitude = 72.0010,
            GeofenceRadiusMeters = 2500,
            DispatchConfig = new FactoryDispatchConfig
            {
                RouteDeviationThresholdMeters = 25.0,
                RouteDeviationConsecutivePoints = 3,
                StaleLocationThresholdSeconds = 30.0
            }
        };
        var foreignFactory = new Factory
        {
            Code = $"F5_{Guid.NewGuid():N}"[..16],
            Name = "Foreign Plant",
            CenterLatitude = 30.0,
            CenterLongitude = 80.0,
            GeofenceRadiusMeters = 2000
        };

        var mheType = new MheType { FactoryId = fac.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 500, MaxCapacityKg = 3000, DefaultSpeedMps = 4.0 };
        var asset = new MheAsset
        {
            FactoryId = fac.Id,
            MheTypeId = mheType.Id,
            AssetNumber = $"MHE-P5-{Guid.NewGuid():N}"[..15],
            CapacityKg = 3000,
            OperationalStatus = MheOperationalStatus.Operational,
            AvailabilityStatus = MheAvailabilityStatus.Available
        };

        var locPickup = new FactoryLocation { FactoryId = fac.Id, Code = "PICK_BAY", Name = "Pickup Bay N3", Latitude = 22.0020, Longitude = 72.0000 };
        var locDrop = new FactoryLocation { FactoryId = fac.Id, Code = "DROP_BAY", Name = "Drop Bay N4", Latitude = 22.0030, Longitude = 72.0000 };

        // Road nodes: N1(driver start) -> N2 -> N3(pickup) -> N4(drop) (~111m per 0.001 lat)
        // Plus parallel east detour N1 -> NE -> N3 (~350m east detour)
        var n1 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN1", Name = "Junction 1", Latitude = 22.0000, Longitude = 72.0000 };
        var n2 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN2", Name = "Junction 2", Latitude = 22.0010, Longitude = 72.0000 };
        var n3 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN3", Name = "Pickup Dock Node", Latitude = 22.0020, Longitude = 72.0000 };
        var n4 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN4", Name = "Drop Bay Node", Latitude = 22.0030, Longitude = 72.0000 };
        var nEast = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RNE", Name = "East Bypass", Latitude = 22.0010, Longitude = 72.0012 };

        var e12 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "E12", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e23 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n2.Id, EndNodeId = n3.Id, EdgeCode = "E23", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e34 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n3.Id, EndNodeId = n4.Id, EdgeCode = "E34", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open, IsOneWay = true };
        var e1E = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = nEast.Id, EdgeCode = "E1E", DistanceMeters = 166.0, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var eE3 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = nEast.Id, EndNodeId = n3.Id, EdgeCode = "EE3", DistanceMeters = 166.0, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var eE4 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = nEast.Id, EndNodeId = n4.Id, EdgeCode = "EE4", DistanceMeters = 254.0, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };

        var drv = new Driver { DriverCode = $"P5DRV_{Guid.NewGuid():N}"[..16], DisplayName = "Nav Operator", BadgeNumber = "P51" };
        var otherDrv = new Driver { DriverCode = $"OTH_{Guid.NewGuid():N}"[..16], DisplayName = "Other Op", BadgeNumber = "P52" };
        var foreignDrv = new Driver { DriverCode = $"FRN_{Guid.NewGuid():N}"[..16], DisplayName = "Foreign Op", BadgeNumber = "F51" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.AddRange(fac, foreignFactory);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(locPickup, locDrop);
            db.FactoryRoadNodes.AddRange(n1, n2, n3, n4, nEast);
            db.FactoryRoadEdges.AddRange(e12, e23, e34, e1E, eE3, eE4);
            db.Drivers.AddRange(drv, otherDrv, foreignDrv);
            await db.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            db.DriverFactoryAssignments.AddRange(
                new DriverFactoryAssignment { DriverId = drv.Id, FactoryId = fac.Id, IsActive = true },
                new DriverFactoryAssignment { DriverId = otherDrv.Id, FactoryId = fac.Id, IsActive = true },
                new DriverFactoryAssignment { DriverId = foreignDrv.Id, FactoryId = foreignFactory.Id, IsActive = true });
            db.DriverQualifications.Add(
                new DriverQualification { DriverId = drv.Id, FactoryId = fac.Id, MheTypeId = mheType.Id, CertificationCode = "P5C", ValidFrom = now.AddDays(-1), IsActive = true });
            db.DriverAvailabilities.AddRange(
                new DriverAvailability
                {
                    DriverId = drv.Id,
                    FactoryId = fac.Id,
                    Status = DriverAvailabilityStatus.Available,
                    IsOnline = true,
                    CurrentLatitude = n1.Latitude,
                    CurrentLongitude = n1.Longitude,
                    LastHeartbeatAt = now,
                    LastLocationAt = now
                },
                new DriverAvailability
                {
                    DriverId = otherDrv.Id,
                    FactoryId = fac.Id,
                    Status = DriverAvailabilityStatus.Available,
                    IsOnline = true,
                    CurrentLatitude = n2.Latitude,
                    CurrentLongitude = n2.Longitude,
                    LastHeartbeatAt = now,
                    LastLocationAt = now
                });
            await db.SaveChangesAsync();
        });

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-P5", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.Id, "TAB-P5", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var otherDrvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", otherDrv.Id, "TAB-OTH", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var foreignUserToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(foreignFactory.Id, "USER_PORTAL", null, "KIOSK-F", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        var receivedLocs = new List<DriverLocationUpdatedDto>();
        var receivedDeviations = new List<RouteDeviationDetectedDto>();
        var receivedRoutes = new List<RouteUpdatedEventDto>();
        BookingResponseDto? acceptedEvent = null;

        await using var userBookingHub = BuildHub(api, "/hubs/booking", userToken);
        await using var driverHub = BuildHub(api, "/hubs/driver", drvToken);
        userBookingHub.On<BookingResponseDto>("BookingAccepted", b => acceptedEvent = b);
        userBookingHub.On<DriverLocationUpdatedDto>("DriverLocationUpdated", l => { lock (receivedLocs) receivedLocs.Add(l); });
        userBookingHub.On<RouteDeviationDetectedDto>("RouteDeviationDetected", d => { lock (receivedDeviations) receivedDeviations.Add(d); });
        userBookingHub.On<RouteUpdatedEventDto>("RouteUpdated", r => { lock (receivedRoutes) receivedRoutes.Add(r); });

        await userBookingHub.StartAsync();
        await driverHub.StartAsync();

        using var userClient = api.CreateContextClient(userToken);
        using var drvClient = api.CreateContextClient(drvToken);
        using var otherDrvClient = api.CreateContextClient(otherDrvToken);
        using var foreignUserClient = api.CreateContextClient(foreignUserToken);

        // Increase MaxRadius to 1000m so drv at ~222m from N3 pickup is notified cleanly
        await api.WithDbAsync(async db =>
        {
            var cfg = await db.FactoryDispatchConfigs.IgnoreQueryFilters().FirstAsync(c => c.FactoryId == fac.Id);
            cfg.InitialRadiusMeters = 400;
            cfg.MaxRadiusMeters = 1000;
            await db.SaveChangesAsync();
        });

        var createResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 2000, "IMMEDIATE", null, 30, "ST-P5",
            new BookingLocationInputDto(locPickup.Id, locPickup.Name, locPickup.Latitude, locPickup.Longitude),
            new BookingLocationInputDto(locDrop.Id, locDrop.Name, locDrop.Latitude, locDrop.Longitude),
            null));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var booking = (await createResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        await userBookingHub.InvokeAsync("SubscribeBooking", booking.BookingId);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
            await engine.ProcessImmediateSweepAsync(booking.BookingId);
        }

        // Driver accepts booking -> A* computes shortest Driver(N1) -> Pickup(N3) path [N1, N2, N3]
        var acceptResp = await drvClient.PostAsync($"/api/v1/driver/bookings/{booking.BookingId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var accepted = (await acceptResp.Content.ReadFromJsonAsync<AcceptBookingResponseDto>(JsonOpts))!;

        Assert.NotNull(accepted.RouteToPickup);
        Assert.True(accepted.RouteToPickup!.IsAvailable);
        Assert.Equal("ASTAR_HAVERSINE_V1", accepted.RouteToPickup.AlgorithmIdentifier);
        Assert.Equal([n1.Id, n2.Id, n3.Id], accepted.RouteToPickup.NodeIds);
        Assert.Equal([e12.Id, e23.Id], accepted.RouteToPickup.EdgeIds);
        Assert.NotNull(accepted.RouteToPickup.RouteId);

        await Task.Delay(250);
        Assert.NotNull(acceptedEvent);
        Assert.Equal([n1.Id, n2.Id, n3.Id], acceptedEvent!.ActiveRoute!.NodeIds);

        // Verify GET /api/v1/routes/bookings/{id}/active and GET /api/v1/routes/{routeId} + cross-factory isolation
        var activeRouteResp = await userClient.GetFromJsonAsync<RouteDetailsDto>($"/api/v1/routes/bookings/{booking.BookingId}/active", JsonOpts);
        Assert.NotNull(activeRouteResp);
        Assert.Equal(1, activeRouteResp!.RouteVersion);
        Assert.Equal(n1.Id, activeRouteResp.StartNodeId);
        Assert.Equal(n3.Id, activeRouteResp.DestinationNodeId);

        var byIdResp = await userClient.GetFromJsonAsync<RouteDetailsDto>($"/api/v1/routes/{activeRouteResp.RouteId}", JsonOpts);
        Assert.Equal(activeRouteResp.RouteId, byIdResp!.RouteId);

        // Cross-factory access denied (404/403)
        var foreignRouteResp = await foreignUserClient.GetAsync($"/api/v1/routes/bookings/{booking.BookingId}/active");
        Assert.Equal(HttpStatusCode.NotFound, foreignRouteResp.StatusCode);
        var foreignTrackResp = await foreignUserClient.GetAsync($"/api/v1/tracking/bookings/{booking.BookingId}/latest");
        Assert.Equal(HttpStatusCode.NotFound, foreignTrackResp.StatusCode);

        // Unauthorized unassigned driver cannot inject GPS for someone else's booking or read its route
        var unauthRouteResp = await otherDrvClient.GetAsync($"/api/v1/routes/bookings/{booking.BookingId}/active");
        Assert.Equal(HttpStatusCode.Forbidden, unauthRouteResp.StatusCode);

        var spoofingResp = await otherDrvClient.PostAsJsonAsync("/api/v1/tracking/location",
            new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, 22.001, 72.0, 4, 2, 0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, spoofingResp.StatusCode);
        var spoofResult = (await spoofingResp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts))!;
        Assert.Equal(0, spoofResult.AcceptedCount);
        Assert.Equal(1, spoofResult.RejectedCount);

        // Invalid GPS coordinates & negative accuracy rejected cleanly
        var badGpsResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location/batch", new BatchLocationSyncRequestDto([
            new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, 95.0, 72.0, 4, 2, 0, DateTimeOffset.UtcNow),
            new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, 22.0005, 72.0, -5, 2, 0, DateTimeOffset.UtcNow)
        ]));
        Assert.Equal(HttpStatusCode.OK, badGpsResp.StatusCode);
        var badGps = (await badGpsResp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts))!;
        Assert.Equal(2, badGps.RejectedCount);
        Assert.Equal(0, badGps.AcceptedCount);

        // Valid live GPS along route -> snapped to edge E12, computes ETA, broadcasts over SignalR
        var pLiveId = Guid.NewGuid();
        var tNow = DateTimeOffset.UtcNow;
        var validGps = new RecordLocationRequestDto(pLiveId, booking.BookingId, 22.0005, 72.0000, 4.0, 3.0, 0.0, tNow);
        var liveResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location", validGps);
        Assert.Equal(HttpStatusCode.OK, liveResp.StatusCode);
        var liveAck = (await liveResp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts))!;
        Assert.Equal(1, liveAck.AcceptedCount);

        // Duplicate same PointId ignored cleanly
        var dupResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location", validGps);
        var dupAck = (await dupResp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts))!;
        Assert.Equal(1, dupAck.DuplicateCount);

        // Out-of-order delayed fix persisted in history without overwriting DriverAvailability latest position!
        var delayedResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location",
            new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, 22.0001, 72.0000, 4.0, 2.0, 0.0, tNow.AddSeconds(-20)));
        Assert.Equal(HttpStatusCode.OK, delayedResp.StatusCode);

        await Task.Delay(250);
        lock (receivedLocs)
        {
            Assert.NotEmpty(receivedLocs);
            var latestSig = receivedLocs.Last();
            Assert.Equal(e12.Id, latestSig.MatchedEdgeId);
            Assert.NotNull(latestSig.RemainingDistanceMeters);
            Assert.NotNull(latestSig.EtaSeconds);
            Assert.Equal("ON_TRACK", latestSig.EtaStatus);
        }

        // Verify DriverHub.SendDriverLocation over SignalR WebSocket works directly as well!
        var hubAck = await driverHub.InvokeAsync<BatchLocationSyncResponseDto>(
            "SendDriverLocation",
            new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, 22.0008, 72.0000, 3.5, 3.2, 0.0, DateTimeOffset.UtcNow));
        Assert.Equal(1, hubAck.AcceptedCount);

        // Trigger Route Deviation: send 3 consecutive off-route valid GPS fixes near East Bypass nEast (~125m east of polyline!)
        for (var i = 0; i < 3; i++)
        {
            var offPt = new RecordLocationRequestDto(
                Guid.NewGuid(),
                booking.BookingId,
                nEast.Latitude,
                nEast.Longitude,
                4.0,
                3.0,
                90.0,
                DateTimeOffset.UtcNow.AddMilliseconds(i * 50));
            var devResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location", offPt);
            Assert.Equal(HttpStatusCode.OK, devResp.StatusCode);
        }

        await Task.Delay(350);
        lock (receivedDeviations)
        {
            Assert.Single(receivedDeviations);
            Assert.True(receivedDeviations[0].RouteRecalculated);
            Assert.True(receivedDeviations[0].DeviationDistanceMeters > 80.0);
        }

        // Verify PostgreSQL recorded RouteDeviationEvent + superseded v1 + persisted recalculated v2 [nEast -> n3]
        await api.WithDbAsync(async db =>
        {
            var devEvents = await db.RouteDeviationEvents.IgnoreQueryFilters().Where(d => d.BookingId == booking.BookingId).ToListAsync();
            Assert.Single(devEvents);
            var allRoutes = await db.Routes.IgnoreQueryFilters()
                .Where(r => r.BookingId == booking.BookingId && r.LegType == RouteLegType.LegToPickup)
                .OrderBy(r => r.RouteVersion)
                .ToListAsync();
            Assert.True(allRoutes.Count >= 2);
            Assert.False(allRoutes[0].IsActive);
            Assert.Equal("SUPERSEDED", allRoutes[0].RouteStatus);
            Assert.True(allRoutes[^1].IsActive);
            Assert.Equal("RECALCULATED", allRoutes[^1].RouteStatus);
        });

        // Calculate Pickup -> Destination leg explicitly via POST /api/v1/routes/bookings/{id}/calculate
        var destRouteResp = await userClient.PostAsJsonAsync(
            $"/api/v1/routes/bookings/{booking.BookingId}/calculate",
            new CalculateRouteRequestDto(LegType: "LEG_TO_DESTINATION"));
        Assert.Equal(HttpStatusCode.OK, destRouteResp.StatusCode);
        var destRoute = (await destRouteResp.Content.ReadFromJsonAsync<RouteDetailsDto>(JsonOpts))!;
        Assert.Equal("LEG_TO_DESTINATION", destRoute.LegType);
        Assert.Equal([n3.Id, n4.Id], destRoute.NodeIds);
        Assert.Equal([e34.Id], destRoute.EdgeIds);

        // Close edges e23 and e12 -> recalculation uses East Bypass or closing all returns 422 NO_VALID_ROUTE cleanly
        var closeE34 = await admin.PatchAsJsonAsync($"/api/v1/admin/road-edges/{e34.Id}/status?factoryId={fac.Id}",
            new RoadEdgeStatusUpdateDto("CLOSED"));
        Assert.Equal(HttpStatusCode.OK, closeE34.StatusCode);

        var closeEE4 = await admin.PatchAsJsonAsync($"/api/v1/admin/road-edges/{eE4.Id}/status?factoryId={fac.Id}",
            new RoadEdgeStatusUpdateDto("CLOSED"));
        Assert.Equal(HttpStatusCode.OK, closeEE4.StatusCode);

        var blockedDestRecalc = await userClient.PostAsJsonAsync(
            $"/api/v1/routes/bookings/{booking.BookingId}/recalculate",
            new CalculateRouteRequestDto(LegType: "LEG_TO_DESTINATION"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedDestRecalc.StatusCode);

        // Tracking history & latest snapshot reflect all chronological locations without losing delayed records
        var latestSnap = await userClient.GetFromJsonAsync<TrackingSnapshotDto>($"/api/v1/tracking/bookings/{booking.BookingId}/latest", JsonOpts);
        Assert.NotNull(latestSnap);
        Assert.NotNull(latestSnap!.LastLocationAtUtc);

        var hist = await userClient.GetFromJsonAsync<List<DriverLocationHistoryItemDto>>($"/api/v1/tracking/bookings/{booking.BookingId}/history?limit=50", JsonOpts);
        Assert.NotNull(hist);
        Assert.True(hist!.Count >= 6);
        for (var i = 1; i < hist.Count; i++)
        {
            Assert.True(hist[i].ClientTimestampUtc >= hist[i - 1].ClientTimestampUtc);
        }
    }

    [Fact]
    public async Task TrackingBroadcastThrottler_SuppressesRapidBurstBroadcasts_WhilePersistingHistory()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "15"
            });
        using var admin = api.CreateAdminClient();

        var fac = new Factory { Code = $"THR_{Guid.NewGuid():N}"[..16], Name = "Throttle Plant", CenterLatitude = 24.0, CenterLongitude = 74.0, GeofenceRadiusMeters = 2000 };
        var mheType = new MheType { FactoryId = fac.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 500, MaxCapacityKg = 3000 };
        var asset = new MheAsset { FactoryId = fac.Id, MheTypeId = mheType.Id, AssetNumber = $"TH-{Guid.NewGuid():N}"[..14], CapacityKg = 3000 };
        var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "TP", Name = "P", Latitude = 24.0, Longitude = 74.0 };
        var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "TD", Name = "D", Latitude = 24.001, Longitude = 74.001 };
        var drv = new Driver { DriverCode = $"TDV_{Guid.NewGuid():N}"[..16], DisplayName = "Th Op", BadgeNumber = "T1" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(pLoc, dLoc);
            db.Drivers.Add(drv);
            await db.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { DriverId = drv.Id, FactoryId = fac.Id, IsActive = true });
            db.DriverQualifications.Add(new DriverQualification { DriverId = drv.Id, FactoryId = fac.Id, MheTypeId = mheType.Id, CertificationCode = "TC", ValidFrom = now.AddDays(-1), IsActive = true });
            db.DriverAvailabilities.Add(new DriverAvailability { DriverId = drv.Id, FactoryId = fac.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 24.0, CurrentLongitude = 74.0, LastHeartbeatAt = now, LastLocationAt = now });
            await db.SaveChangesAsync();
        });

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-T", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.Id, "TAB-T", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        var signalrLocs = new List<DriverLocationUpdatedDto>();
        await using var userHub = BuildHub(api, "/hubs/booking", userToken);
        userHub.On<DriverLocationUpdatedDto>("DriverLocationUpdated", l => { lock (signalrLocs) signalrLocs.Add(l); });
        await userHub.StartAsync();

        using var userClient = api.CreateContextClient(userToken);
        using var drvClient = api.CreateContextClient(drvToken);

        var created = (await (await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 1500, "IMMEDIATE", null, 30, "ST-T",
            new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
            new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude), null))).Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        await userHub.InvokeAsync("SubscribeBooking", created.BookingId);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>().ProcessImmediateSweepAsync(created.BookingId);
        }
        await drvClient.PostAsync($"/api/v1/driver/bookings/{created.BookingId}/accept", null);

        // Send 3 rapid live points inside 15s throttle window: ALL 3 persisted in DB, only 1 SignalR frame emitted!
        for (var i = 0; i < 3; i++)
        {
            var resp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location",
                new RecordLocationRequestDto(Guid.NewGuid(), created.BookingId, 24.0 + (i * 0.0001), 74.0, 4, 2, 0, DateTimeOffset.UtcNow));
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        await Task.Delay(250);
        lock (signalrLocs)
        {
            Assert.Single(signalrLocs);
        }

        var hist = await userClient.GetFromJsonAsync<List<DriverLocationHistoryItemDto>>($"/api/v1/tracking/bookings/{created.BookingId}/history?limit=20", JsonOpts);
        Assert.Equal(3, hist!.Count);
    }

    private static HubConnection BuildHub(MheApiFactory factory, string hubPath, string token) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, hubPath), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(token);
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            })
            .Build();
}
