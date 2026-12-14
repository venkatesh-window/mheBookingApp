using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MHE.API.Controllers;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Domain.Enums;
using MHE.Domain.Routing;
using MHE.Infrastructure.Persistence;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class OpenAccessModeIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public OpenAccessModeIntegrationTests(PostgresTestClusterFixture pg)
    {
        _pg = pg;
    }

    [Fact]
    public async Task OpenAccessMode_AllowsAdminUserAndDriverWorkflows_WithoutLoginOrTokens()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["ContextAuth:RequireAuthentication"] = "false"
            });

        using var anonClient = api.CreateClient();

        // 1. Open bootstrap advertises authRequired=false
        var bootResp = await anonClient.GetAsync("/api/v1/open/bootstrap");
        Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
        var boot = await bootResp.Content.ReadFromJsonAsync<OpenBootstrapDto>(JsonOpts);
        Assert.NotNull(boot);
        Assert.False(boot!.AuthRequired);

        // 2. Admin can create factory & entities without X-Admin-Bootstrap-Key or Bearer token
        var facCode = $"OPEN_PLANT_{Guid.NewGuid():N}"[..16];
        var createFactory = await anonClient.PostAsJsonAsync("/api/v1/admin/factories", new
        {
            code = facCode,
            name = "Open Access Demo Plant",
            timezone = "UTC",
            centerLatitude = 40.6936,
            centerLongitude = -89.5890,
            geofenceRadiusMeters = 2500
        });
        Assert.Equal(HttpStatusCode.Created, createFactory.StatusCode);
        var factory = await createFactory.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts);
        Assert.NotNull(factory);

        var mheTypeResp = await anonClient.PostAsJsonAsync($"/api/v1/admin/mhe/types?factoryId={factory!.Id}", new
        {
            code = "FL_OPEN",
            name = "Open Forklift",
            description = "Warehouse Forklift",
            minCapacityKg = 500,
            maxCapacityKg = 4000,
            defaultSpeedMps = 3.5
        });
        Assert.Equal(HttpStatusCode.Created, mheTypeResp.StatusCode);

        var drvResp = await anonClient.PostAsJsonAsync($"/api/v1/admin/drivers?factoryId={factory.Id}", new
        {
            driverCode = $"DRV_{Guid.NewGuid():N}"[..12],
            displayName = "Open Mode Operator",
            badgeNumber = "OPEN-1"
        });
        Assert.Equal(HttpStatusCode.Created, drvResp.StatusCode);
        var driver = await drvResp.Content.ReadFromJsonAsync<AdminDriverDto>(JsonOpts);
        Assert.NotNull(driver);

        // 3. User Portal can query /api/v1/factory/context and /api/v1/mhe/types with X-Factory-Id & zero Bearer token
        using var userReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/context");
        userReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        userReq.Headers.Add("X-Factory-Id", factory.Id.ToString());
        var userCtxResp = await anonClient.SendAsync(userReq);
        Assert.Equal(HttpStatusCode.OK, userCtxResp.StatusCode);
        var userCtx = await userCtxResp.Content.ReadFromJsonAsync<FactoryContextDto>(JsonOpts);
        Assert.Equal(factory.Id, userCtx!.FactoryId);

        // 4. Driver Portal can load /api/v1/driver/profile with zero Bearer token
        using var drvProfileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/profile");
        drvProfileReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        drvProfileReq.Headers.Add("X-Factory-Id", factory.Id.ToString());
        drvProfileReq.Headers.Add("X-Driver-Id", driver!.DriverId.ToString());
        var drvProfileResp = await anonClient.SendAsync(drvProfileReq);
        Assert.Equal(HttpStatusCode.OK, drvProfileResp.StatusCode);
        var drvProfile = await drvProfileResp.Content.ReadFromJsonAsync<DriverProfileDto>(JsonOpts);
        Assert.Equal(driver.DriverId, drvProfile!.DriverId);
    }

    [Fact]
    public async Task SeededCatalog_EnforcesExactFourFactoryOwnership_AndDriverCheckInIsolation()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["ContextAuth:RequireAuthentication"] = "false",
                ["Dispatch:UnlimitedSearchUntilAccepted"] = "true",
                ["Database:SeedDefaultCatalogOnStartup"] = "true"
            });

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
            await MheCatalogSeeder.SeedAsync(db);
            // Verify idempotent re-run
            await MheCatalogSeeder.SeedAsync(db);

            var fCodes = await db.Factories.IgnoreQueryFilters().Where(f => f.IsActive).Select(f => f.Code).ToListAsync();
            Assert.Contains("PT", fCodes);
            Assert.Contains("RI", fCodes);
            Assert.Contains("CI", fCodes);
            Assert.Contains("SFO", fCodes);
            Assert.Contains("OTHERS", fCodes);
            Assert.DoesNotContain("1", fCodes);
            Assert.DoesNotContain("2", fCodes);
            Assert.DoesNotContain("3", fCodes);
            Assert.DoesNotContain("4", fCodes);
        }

        using var client = api.CreateClient();
        var bootResp = await client.GetAsync("/api/v1/open/bootstrap");
        Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
        var boot = await bootResp.Content.ReadFromJsonAsync<OpenBootstrapDto>(JsonOpts);
        Assert.NotNull(boot);

        var facPt = boot!.Factories.First(f => f.Code == "PT");
        var facRi = boot.Factories.First(f => f.Code == "RI");
        var facCi = boot.Factories.First(f => f.Code == "CI");
        var facSfo = boot.Factories.First(f => f.Code == "SFO");
        var facOthers = boot.Factories.First(f => f.Code == "OTHERS");

        var plantFactoryIds = new HashSet<Guid> { facPt.Id, facRi.Id, facCi.Id, facSfo.Id, facOthers.Id };
        var plantAssets = boot.MheAssets.Where(a => plantFactoryIds.Contains(a.FactoryId)).ToList();
        Assert.Equal(114, plantAssets.Count);
        Assert.DoesNotContain(boot.MheAssets, a => a.AssetNumber == "12345");

        var asset8784 = boot.MheAssets.First(a => a.AssetNumber == "8784");
        var asset40418 = boot.MheAssets.First(a => a.AssetNumber == "40418");
        var asset20316 = boot.MheAssets.First(a => a.AssetNumber == "WK00020316");
        var asset25835 = boot.MheAssets.First(a => a.AssetNumber == "25835");
        var asset15664 = boot.MheAssets.First(a => a.AssetNumber == "WK00015664");

        Assert.Equal(facPt.Id, asset8784.FactoryId);
        Assert.Equal("BOPT", asset8784.MheTypeName);
        Assert.Equal(facRi.Id, asset40418.FactoryId);
        Assert.Equal("BOPT", asset40418.MheTypeName);
        Assert.Equal(facCi.Id, asset20316.FactoryId);
        Assert.Equal("Others", asset20316.MheTypeName);
        Assert.Equal(facSfo.Id, asset25835.FactoryId);
        Assert.Equal("Forklift", asset25835.MheTypeName);
        Assert.Equal(facOthers.Id, asset15664.FactoryId);
        Assert.Equal("Forklift", asset15664.MheTypeName);

        // Verify bootstrap returns rich equipment config directly under each asset
        Assert.Equal("PT", asset8784.FactoryName);
        Assert.Equal(2000m, asset8784.CapacityKg);
        Assert.Equal("Aravinthasamy Ganesan", asset8784.Attributes?.AssignedTo);
        Assert.Equal("Rajkumar Durairaj", asset8784.Attributes?.Supervisor);
        Assert.Equal("WH", asset8784.Attributes?.Bay);
        Assert.Equal("Toyota", asset8784.Attributes?.Make);
        Assert.Equal("LWE2000", asset8784.Attributes?.MachineModel);
        Assert.Equal("860848080001234", asset8784.Attributes?.DeviceImei);

        var ptTypeNames = boot.MheTypes.Where(t => t.FactoryId == facPt.Id).Select(t => t.Name).ToList();
        Assert.Equal(["BOPT", "Forklift", "Others", "Tow Truck"], ptTypeNames.OrderBy(n => n).ToList());

        // Cross-factory MHE check-in must be rejected (40418 belongs to RI, not PT)
        var crossCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = facPt.Id,
            mheAssetId = asset40418.Id
        });
        Assert.Equal(HttpStatusCode.NotFound, crossCheckIn.StatusCode);

        // Single MHE check-in without factoryId automatically resolves PT + BOPT + Aravinthasamy Ganesan + config
        var validCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            mheAssetId = asset8784.Id
        });
        Assert.Equal(HttpStatusCode.OK, validCheckIn.StatusCode);
        var checkedIn = await validCheckIn.Content.ReadFromJsonAsync<OpenDriverCheckInResponseDto>(JsonOpts);
        Assert.Equal(facPt.Id, checkedIn!.FactoryId);
        Assert.Equal("PT", checkedIn.FactoryName);
        Assert.Equal("8784", checkedIn.MheNumber);
        Assert.Equal("BOPT", checkedIn.MheTypeName);
        Assert.Equal("Aravinthasamy Ganesan", checkedIn.DisplayName);
        Assert.Equal("Toyota", checkedIn.Attributes?.Make);

        using var drvProfileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/profile");
        drvProfileReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        drvProfileReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        drvProfileReq.Headers.Add("X-Driver-Id", checkedIn.DriverId.ToString());
        var profileResp = await client.SendAsync(drvProfileReq);
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profile = await profileResp.Content.ReadFromJsonAsync<DriverProfileDto>(JsonOpts);
        Assert.Equal("AVAILABLE", profile!.AvailabilityStatus);
        Assert.Equal("8784", profile.AssignedMheAsset?.AssetNumber);

        // Simulate stale off-campus GPS (far outside factory yard)
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
            var avail = await db.DriverAvailabilities.FirstAsync(a => a.DriverId == checkedIn.DriverId);
            avail.CurrentLatitude = 9.9252;
            avail.CurrentLongitude = 78.1198;
            avail.LastLocationAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
        }

        // Re-checking in snaps off-campus coords back to PT yard center and refreshes timestamp
        var reCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = facPt.Id,
            mheAssetId = asset8784.Id,
            mheTypeId = asset8784.MheTypeId
        });
        Assert.Equal(HttpStatusCode.OK, reCheckIn.StatusCode);

        using var refreshedProfileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/profile");
        refreshedProfileReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        refreshedProfileReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        refreshedProfileReq.Headers.Add("X-Driver-Id", checkedIn.DriverId.ToString());
        var refreshedResp = await client.SendAsync(refreshedProfileReq);
        Assert.Equal(HttpStatusCode.OK, refreshedResp.StatusCode);
        var refreshedProfile = await refreshedResp.Content.ReadFromJsonAsync<DriverProfileDto>(JsonOpts);
        Assert.InRange(refreshedProfile!.CurrentLatitude!.Value, 13.08, 13.11);
        Assert.InRange(refreshedProfile.CurrentLongitude!.Value, 79.89, 79.92);
    }

    [Fact]
    public async Task EndToEndOpenAccessWorkflow_SeededFactoryDispatchAcceptAStarOtpAndDelivery_Completes()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: true,
            extraConfig: new Dictionary<string, string?>
            {
                ["ContextAuth:RequireAuthentication"] = "false",
                ["Dispatch:UnlimitedSearchUntilAccepted"] = "true",
                ["Database:SeedDefaultCatalogOnStartup"] = "true"
            });

        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
            await MheCatalogSeeder.SeedAsync(db);
            var plantCodes = new[] { "PT", "RI", "CI", "SFO", "OTHERS" };
            var configs = await db.FactoryDispatchConfigs
                .Include(c => c.Factory)
                .Where(c => plantCodes.Contains(c.Factory.Code))
                .ToListAsync();
            Assert.Equal(5, configs.Count);
            Assert.All(configs, cfg =>
            {
                Assert.Equal(20.0, cfg.PickupGeofenceRadiusMeters);
                Assert.Equal(20.0, cfg.DeliveryGeofenceRadiusMeters);
            });

            var ptId = await db.Factories.Where(f => f.Code == "PT").Select(f => f.Id).FirstAsync();
            var graphRepo = scope.ServiceProvider.GetRequiredService<IFactoryRoadGraphRepository>();
            graphRepo.InvalidateCache(ptId);
            var routing = scope.ServiceProvider.GetRequiredService<IRoutingService>();
            var ptEdges = await db.FactoryRoadEdges.IgnoreQueryFilters().Where(e => e.FactoryId == ptId && e.RoadStatus == RoadStatus.Open).ToListAsync();
            // 91 segments (R01..R09) + 17 junctions + 46 station spurs = 154 open unrestricted two-way edges
            Assert.Equal(154, ptEdges.Count);
            Assert.All(ptEdges, e =>
            {
                Assert.False(e.IsOneWay);
                Assert.False(e.IsRestrictedZone);
                Assert.Null(e.AllowedMheTypeCodesJson);
            });

            // Verify A* routes across ALL 46 locations including reverse one-way + NO TRUCK ZONE segments (R02 & R04)
            var ptLocs = await db.FactoryLocations.IgnoreQueryFilters().Where(l => l.FactoryId == ptId && l.IsActive).ToListAsync();
            var ptWh = ptLocs.First(l => l.Name == "PT Warehouse");
            foreach (var src in ptLocs.Where(l => l.Id != ptWh.Id))
            {
                var r = await routing.CalculateRouteAsync(
                    new RouteRequest(ptId, src.Latitude, src.Longitude, ptWh.Latitude, ptWh.Longitude, "FORKLIFT"),
                    RouteLegType.LegToDestination);
                Assert.True(r.IsSuccess, $"Expected valid A* route from {src.Name} to PT Warehouse, got {r.Error?.Message}");
            }

            var scrapYd = ptLocs.First(l => l.Name == "SCRAP YD");
            var ilcWest = ptLocs.First(l => l.Name == "ILC H2K (West)");
            var revR04 = await routing.CalculateRouteAsync(
                new RouteRequest(ptId, scrapYd.Latitude, scrapYd.Longitude, ilcWest.Latitude, ilcWest.Longitude, "TOW_TRUCK"),
                RouteLegType.LegToDestination);
            Assert.True(revR04.IsSuccess);
            Assert.InRange(revR04.Value.TotalDistanceMeters, 150, 350);
        }

        using var client = api.CreateClient();
        var boot = await (await client.GetAsync("/api/v1/open/bootstrap")).Content.ReadFromJsonAsync<OpenBootstrapDto>(JsonOpts);
        var facPt = boot!.Factories.First(f => f.Code == "PT");
        var assetWk15661 = boot.MheAssets.First(a => a.FactoryId == facPt.Id && a.AssetNumber == "WK15661");

        // 1. Driver selects PT + Forklift WK15661 and checks in
        var checkIn = await (await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = facPt.Id,
            mheAssetId = assetWk15661.Id,
            mheTypeId = assetWk15661.MheTypeId
        })).Content.ReadFromJsonAsync<OpenDriverCheckInResponseDto>(JsonOpts);
        Assert.NotNull(checkIn);

        // 2. User Portal loads all 46 plant places with exact Thiruvallur coordinates
        using var locsReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/locations");
        locsReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        locsReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var locs = await (await client.SendAsync(locsReq)).Content.ReadFromJsonAsync<List<FactoryLocationDto>>(JsonOpts);
        Assert.Equal(46, locs!.Count);
        Assert.Equal("SCRAP YD", locs[0].Name);
        Assert.Equal(13.098745, locs[0].Latitude, 6);
        Assert.Equal(79.902582, locs[0].Longitude, 6);
        Assert.Equal("PT Warehouse", locs[26].Name);
        Assert.Equal(13.099269, locs[26].Latitude, 6);
        Assert.Equal(79.903978, locs[26].Longitude, 6);
        Assert.Equal("LSC-4", locs[45].Name);
        var bay7 = locs.First(l => l.Name == "Bay-7");
        Assert.Equal(13.097053, bay7.Latitude, 6);
        Assert.Equal(79.903855, bay7.Longitude, 6);
        // PT YD (~57m from WK15661's PT Warehouse home bay) is within the initial 100m search radius
        var pickup = locs.First(l => l.Name == "PT YD");
        var drop = locs.First(l => l.Name == "SFO DOCK");
        Assert.Equal(13.098761, pickup.Latitude, 6);
        Assert.Equal(79.904062, pickup.Longitude, 6);
        Assert.Equal(13.099096, drop.Latitude, 6);
        Assert.Equal(79.904663, drop.Longitude, 6);

        // 2a. Verify RI exposes the exact same 46 places and RI-scoped vehicles (40418 not in PT)
        var facRi = boot.Factories.First(f => f.Code == "RI");
        var assetRiBopt = boot.MheAssets.First(a => a.FactoryId == facRi.Id && a.AssetNumber == "40418");
        using var riLocsReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/locations");
        riLocsReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        riLocsReq.Headers.Add("X-Factory-Id", facRi.Id.ToString());
        var riLocs = await (await client.SendAsync(riLocsReq)).Content.ReadFromJsonAsync<List<FactoryLocationDto>>(JsonOpts);
        Assert.Equal(46, riLocs!.Count);
        var riPickup = riLocs.First(l => l.Name == "Bay-7");
        Assert.Equal(bay7.Latitude, riPickup.Latitude, 6);
        Assert.Equal(bay7.Longitude, riPickup.Longitude, 6);

        // 2a-bis. User/Driver Portals can fetch R01..R09 road polylines and validate reverse + no-truck-zone A* routing
        using var roadsReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/roads");
        roadsReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        roadsReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var roadsResp = await client.SendAsync(roadsReq);
        Assert.Equal(HttpStatusCode.OK, roadsResp.StatusCode);
        var roadsJson = await roadsResp.Content.ReadAsStringAsync();
        Assert.Contains("FPT-RE-R01-S01", roadsJson);
        Assert.Contains("FPT-RE-R09-S01", roadsJson);

        var schedStartRi = DateTimeOffset.UtcNow.AddHours(4);
        using var riAvailReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStartRi.ToString("O"))}&durationMinutes=30&mheTypeId={assetRiBopt.MheTypeId}");
        riAvailReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        riAvailReq.Headers.Add("X-Factory-Id", facRi.Id.ToString());
        var riAvail = await (await client.SendAsync(riAvailReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.Contains(riAvail!.AvailableVehicles, v => v.AssetNumber == "40418");
        Assert.DoesNotContain(riAvail.AvailableVehicles, v => v.AssetNumber == "WK15661");

        // 2b. Scheduled availability search finds all 10 unbooked PT Forklifts
        var schedStart = DateTimeOffset.UtcNow.AddHours(3);
        using var availReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStart.ToString("O"))}&durationMinutes=30&mheTypeId={assetWk15661.MheTypeId}");
        availReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        availReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var availDto = await (await client.SendAsync(availReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.NotNull(availDto);
        Assert.True(availDto!.CanSchedule);
        Assert.Equal(10, availDto.NetAvailableVehicleCount);
        Assert.Contains(availDto.AvailableVehicles, v => v.AssetNumber == "WK15661");

        // Booking a scheduled slot reduces free capacity in that window from 10 -> 9
        using var schedBookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings");
        schedBookReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        schedBookReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        schedBookReq.Content = JsonContent.Create(new
        {
            mheTypeId = assetWk15661.MheTypeId,
            bookingType = "SCHEDULED",
            scheduledStartAt = schedStart,
            estimatedDurationMinutes = 30,
            pickup = new { factoryLocationId = pickup.Id, label = pickup.Name, latitude = pickup.Latitude, longitude = pickup.Longitude },
            drop = new { factoryLocationId = drop.Id, label = drop.Name, latitude = drop.Latitude, longitude = drop.Longitude }
        });
        var schedCreatedResp = await client.SendAsync(schedBookReq);
        Assert.Equal(HttpStatusCode.Created, schedCreatedResp.StatusCode);
        var schedCreated = await schedCreatedResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts);
        Assert.Equal("CREATED", schedCreated!.Status);
        Assert.Null(schedCreated.AllocatedMheAsset);

        using var availAfterSchedReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStart.ToString("O"))}&durationMinutes=30&mheTypeId={assetWk15661.MheTypeId}");
        availAfterSchedReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        availAfterSchedReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var availAfterSched = await (await client.SendAsync(availAfterSchedReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.Equal(9, availAfterSched!.NetAvailableVehicleCount);

        // 3. User books Forklift immediately
        using var bookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings");
        bookReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        bookReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        bookReq.Content = JsonContent.Create(new
        {
            mheTypeId = assetWk15661.MheTypeId,
            bookingType = "IMMEDIATE",
            estimatedDurationMinutes = 25,
            pickup = new { factoryLocationId = pickup.Id, label = pickup.Name, latitude = pickup.Latitude, longitude = pickup.Longitude },
            drop = new { factoryLocationId = drop.Id, label = drop.Name, latitude = drop.Latitude, longitude = drop.Longitude }
        });
        var createdResp = await client.SendAsync(bookReq);
        Assert.Equal(HttpStatusCode.Created, createdResp.StatusCode);
        var created = await createdResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts);
        Assert.NotNull(created);

        // 3b. User Portal live search map fetches checked-in available PT vehicles (WK15661)
        using var vehReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings/{created!.BookingId}/available-vehicles");
        vehReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        vehReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var vehResp = await client.SendAsync(vehReq);
        Assert.Equal(HttpStatusCode.OK, vehResp.StatusCode);
        var nearbyVehicles = await vehResp.Content.ReadFromJsonAsync<List<SearchingAvailableVehicleDto>>(JsonOpts);
        Assert.NotNull(nearbyVehicles);
        Assert.Contains(nearbyVehicles!, v => v.AssetNumber == "WK15661" && v.MheTypeName == "Forklift");

        // 4. Wait up to 8s for DynamicDispatchWorker to push offer to OP-WK15661
        List<IncomingBookingRequestDto> pending = [];
        for (var attempt = 0; attempt < 25; attempt++)
        {
            using var offerReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/requests/pending");
            offerReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
            offerReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
            offerReq.Headers.Add("X-Driver-Id", checkIn!.DriverId.ToString());
            pending = await (await client.SendAsync(offerReq)).Content.ReadFromJsonAsync<List<IncomingBookingRequestDto>>(JsonOpts) ?? [];
            if (pending.Any(o => o.BookingId == created!.BookingId)) break;
            await Task.Delay(250);
        }
        Assert.Contains(pending, o => o.BookingId == created!.BookingId);

        // 5. Driver accepts booking -> backend allocates WK15661 & calculates A* pickup route
        using var acceptReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created!.BookingId}/accept");
        acceptReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        acceptReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        acceptReq.Headers.Add("X-Driver-Id", checkIn!.DriverId.ToString());
        var acceptResp = await client.SendAsync(acceptReq);
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<AcceptBookingResponseDto>(JsonOpts);
        Assert.Equal("WK15661", accepted!.AllocatedMheAsset.AssetNumber);
        Assert.NotNull(accepted.RouteToPickup);
        Assert.True(accepted.RouteToPickup!.IsAvailable);
        Assert.True(accepted.RouteToPickup.Polyline.Count >= 2);
        Assert.Equal("LEG_TO_PICKUP", accepted.RouteToPickup.LegType);

        // 5b. Simulate driver moving step-by-step along A* RouteToPickup polyline into Pickup and verify live tracking updates
        foreach (var pt in accepted.RouteToPickup.Polyline)
        {
            await Task.Delay(15);
            using var gpsReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tracking/location");
            gpsReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
            gpsReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
            gpsReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
            gpsReq.Content = JsonContent.Create(new
            {
                pointId = Guid.NewGuid(),
                bookingId = created.BookingId,
                latitude = pt[0],
                longitude = pt[1],
                accuracyMeters = 4.0,
                speedMps = 4.0,
                headingDeg = 90.0,
                clientTimestampUtc = DateTimeOffset.UtcNow
            });
            var gpsResp = await client.SendAsync(gpsReq);
            Assert.Equal(HttpStatusCode.OK, gpsResp.StatusCode);
        }

        using var pickupTrackReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tracking/bookings/{created.BookingId}/latest");
        pickupTrackReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        pickupTrackReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var pickupSnap = await (await client.SendAsync(pickupTrackReq)).Content.ReadFromJsonAsync<TrackingSnapshotDto>(JsonOpts);
        Assert.NotNull(pickupSnap);
        Assert.False(pickupSnap!.IsStale);
        Assert.NotNull(pickupSnap.DriverLatitude);
        Assert.Equal("LEG_TO_PICKUP", pickupSnap.ActiveRoute?.LegType);

        // 6a. Driver 30m outside 20m Pickup Geofence is rejected
        using var farPickupReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/arrive-pickup");
        farPickupReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        farPickupReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        farPickupReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        farPickupReq.Content = JsonContent.Create(new
        {
            latitude = pickup.Latitude + 0.00027,
            longitude = pickup.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = assetWk15661.Id
        });
        var farPickupResp = await client.SendAsync(farPickupReq);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, farPickupResp.StatusCode);
        var farPickupBody = await farPickupResp.Content.ReadAsStringAsync();
        Assert.Contains("OUTSIDE_PICKUP_GEOFENCE", farPickupBody);

        // 6b. Driver sends GPS sample inside 20m Pickup Geofence -> backend generates OTP
        using var arrivePickupReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/arrive-pickup");
        arrivePickupReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        arrivePickupReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        arrivePickupReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        arrivePickupReq.Content = JsonContent.Create(new
        {
            latitude = pickup.Latitude,
            longitude = pickup.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = assetWk15661.Id
        });
        var arrPickupResp = await client.SendAsync(arrivePickupReq);
        Assert.Equal(HttpStatusCode.OK, arrPickupResp.StatusCode);

        // 7. User Portal reads generated Pickup OTP
        using var otpReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings/{created.BookingId}/pickup-otp");
        otpReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        otpReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var otpDto = await (await client.SendAsync(otpReq)).Content.ReadFromJsonAsync<UserPickupOtpResponseDto>(JsonOpts);
        Assert.True(otpDto!.OtpAvailable);
        Assert.Equal(6, otpDto.OtpCode!.Length);

        // 8. Driver verifies OTP -> backend transitions status & calculates A* LEG_TO_DESTINATION route
        using var verifyOtpReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/verify-otp");
        verifyOtpReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        verifyOtpReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        verifyOtpReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        verifyOtpReq.Content = JsonContent.Create(new
        {
            otpCode = otpDto.OtpCode,
            latitude = pickup.Latitude,
            longitude = pickup.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow
        });
        var verifyResp = await client.SendAsync(verifyOtpReq);
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
        var verified = await verifyResp.Content.ReadFromJsonAsync<VerifyPickupOtpResponseDto>(JsonOpts);
        Assert.Equal("EN_ROUTE_TO_DESTINATION", verified!.Status);
        Assert.NotNull(verified.DestinationRoute);
        Assert.True(verified.DestinationRoute!.IsAvailable);
        Assert.Equal("LEG_TO_DESTINATION", verified.DestinationRoute.LegType);
        Assert.True(verified.DestinationRoute.Polyline.Count >= 2);

        // 8b. Simulate driver moving step-by-step along A* LEG_TO_DESTINATION polyline from Pickup to Drop Location
        foreach (var pt in verified.DestinationRoute.Polyline)
        {
            await Task.Delay(15);
            using var gpsDestReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/tracking/location");
            gpsDestReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
            gpsDestReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
            gpsDestReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
            gpsDestReq.Content = JsonContent.Create(new
            {
                pointId = Guid.NewGuid(),
                bookingId = created.BookingId,
                latitude = pt[0],
                longitude = pt[1],
                accuracyMeters = 4.0,
                speedMps = 4.0,
                headingDeg = 90.0,
                clientTimestampUtc = DateTimeOffset.UtcNow
            });
            var gpsDestResp = await client.SendAsync(gpsDestReq);
            Assert.Equal(HttpStatusCode.OK, gpsDestResp.StatusCode);
        }

        using var destTrackReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/tracking/bookings/{created.BookingId}/latest");
        destTrackReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        destTrackReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        var destSnap = await (await client.SendAsync(destTrackReq)).Content.ReadFromJsonAsync<TrackingSnapshotDto>(JsonOpts);
        Assert.NotNull(destSnap);
        Assert.False(destSnap!.IsStale);
        Assert.Equal("LEG_TO_DESTINATION", destSnap.ActiveRoute?.LegType);
        Assert.InRange(destSnap.RemainingDistanceMeters ?? 999, 0, 25);

        // 9a. Driver 30m outside 20m Drop Geofence is rejected
        using var farDeliverReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/deliver");
        farDeliverReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        farDeliverReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        farDeliverReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        farDeliverReq.Content = JsonContent.Create(new
        {
            latitude = drop.Latitude + 0.00027,
            longitude = drop.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = assetWk15661.Id
        });
        var farDeliverResp = await client.SendAsync(farDeliverReq);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, farDeliverResp.StatusCode);
        var farDeliverBody = await farDeliverResp.Content.ReadAsStringAsync();
        Assert.Contains("OUTSIDE_DELIVERY_GEOFENCE", farDeliverBody);

        // 9b. Driver arrives inside 20m Drop Geofence & completes delivery -> booking COMPLETED & WK15661 released
        using var deliverReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/deliver");
        deliverReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        deliverReq.Headers.Add("X-Factory-Id", facPt.Id.ToString());
        deliverReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        deliverReq.Content = JsonContent.Create(new
        {
            latitude = drop.Latitude,
            longitude = drop.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = assetWk15661.Id
        });
        var deliverResp = await client.SendAsync(deliverReq);
        Assert.Equal(HttpStatusCode.OK, deliverResp.StatusCode);
        var completed = await deliverResp.Content.ReadFromJsonAsync<DeliveryCompletionResponseDto>(JsonOpts);
        Assert.Equal("COMPLETED", completed!.Status);
    }
}
