using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MHE.API.Controllers;
using MHE.Application.DTOs;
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

            var fCodes = await db.Factories.IgnoreQueryFilters().Select(f => f.Code).ToListAsync();
            Assert.Contains("1", fCodes);
            Assert.Contains("2", fCodes);
            Assert.Contains("3", fCodes);
            Assert.Contains("4", fCodes);
        }

        using var client = api.CreateClient();
        var bootResp = await client.GetAsync("/api/v1/open/bootstrap");
        Assert.Equal(HttpStatusCode.OK, bootResp.StatusCode);
        var boot = await bootResp.Content.ReadFromJsonAsync<OpenBootstrapDto>(JsonOpts);
        Assert.NotNull(boot);

        var fac1 = boot!.Factories.First(f => f.Code == "1");
        var fac2 = boot.Factories.First(f => f.Code == "2");
        var asset12345 = boot.MheAssets.First(a => a.AssetNumber == "12345");
        var asset12355 = boot.MheAssets.First(a => a.AssetNumber == "12355");
        var asset12384 = boot.MheAssets.First(a => a.AssetNumber == "12384");
        var asset12385 = boot.MheAssets.First(a => a.AssetNumber == "12385");

        Assert.Equal(fac1.Id, asset12345.FactoryId);
        Assert.Equal("Forklift", asset12345.MheTypeName);
        Assert.Equal(fac2.Id, asset12355.FactoryId);
        Assert.Equal("4", boot.Factories.First(f => f.Id == asset12384.FactoryId).Code);
        Assert.Equal("Stacker", asset12384.MheTypeName);
        Assert.Equal("Others", asset12385.MheTypeName);

        var f1TypeNames = boot.MheTypes.Where(t => t.FactoryId == fac1.Id).Select(t => t.Name).ToList();
        Assert.Equal(["Forklift", "High reach", "Others", "Stacker", "Tow-truck", "Tugger"], f1TypeNames.OrderBy(n => n).ToList());

        // Cross-factory MHE check-in must be rejected (MHE 12355 belongs to Factory 2, not Factory 1)
        var crossCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = fac1.Id,
            mheAssetId = asset12355.Id
        });
        Assert.Equal(HttpStatusCode.NotFound, crossCheckIn.StatusCode);

        // Valid Factory 1 + MHE 12345 check-in binds driver OP-12345 & puts MHE #12345 on profile
        var validCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = fac1.Id,
            mheAssetId = asset12345.Id,
            mheTypeId = asset12345.MheTypeId
        });
        Assert.Equal(HttpStatusCode.OK, validCheckIn.StatusCode);
        var checkedIn = await validCheckIn.Content.ReadFromJsonAsync<OpenDriverCheckInResponseDto>(JsonOpts);
        Assert.Equal("12345", checkedIn!.MheNumber);
        Assert.Equal("Forklift", checkedIn.MheTypeName);

        using var drvProfileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/profile");
        drvProfileReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        drvProfileReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        drvProfileReq.Headers.Add("X-Driver-Id", checkedIn.DriverId.ToString());
        var profileResp = await client.SendAsync(drvProfileReq);
        Assert.Equal(HttpStatusCode.OK, profileResp.StatusCode);
        var profile = await profileResp.Content.ReadFromJsonAsync<DriverProfileDto>(JsonOpts);
        Assert.Equal("AVAILABLE", profile!.AvailabilityStatus);
        Assert.Equal("12345", profile.AssignedMheAsset?.AssetNumber);

        // Simulate stale off-campus GPS (e.g. developer browser geolocation far outside Peoria factory)
        using (var scope = api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MheDbContext>();
            var avail = await db.DriverAvailabilities.FirstAsync(a => a.DriverId == checkedIn.DriverId);
            avail.CurrentLatitude = 9.9252;
            avail.CurrentLongitude = 78.1198;
            avail.LastLocationAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
        }

        // Re-checking in should snap off-campus coords back to Factory 1 center and refresh timestamp
        var reCheckIn = await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = fac1.Id,
            mheAssetId = asset12345.Id,
            mheTypeId = asset12345.MheTypeId
        });
        Assert.Equal(HttpStatusCode.OK, reCheckIn.StatusCode);

        using var refreshedProfileReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/profile");
        refreshedProfileReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        refreshedProfileReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        refreshedProfileReq.Headers.Add("X-Driver-Id", checkedIn.DriverId.ToString());
        var refreshedResp = await client.SendAsync(refreshedProfileReq);
        Assert.Equal(HttpStatusCode.OK, refreshedResp.StatusCode);
        var refreshedProfile = await refreshedResp.Content.ReadFromJsonAsync<DriverProfileDto>(JsonOpts);
        Assert.InRange(refreshedProfile!.CurrentLatitude!.Value, 40.60, 40.80);
        Assert.InRange(refreshedProfile.CurrentLongitude!.Value, -89.70, -89.50);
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
        }

        using var client = api.CreateClient();
        var boot = await (await client.GetAsync("/api/v1/open/bootstrap")).Content.ReadFromJsonAsync<OpenBootstrapDto>(JsonOpts);
        var fac1 = boot!.Factories.First(f => f.Code == "1");
        var asset12345 = boot.MheAssets.First(a => a.FactoryId == fac1.Id && a.AssetNumber == "12345");

        // 1. Driver selects Factory 1 + MHE #12345 and checks in
        var checkIn = await (await client.PostAsJsonAsync("/api/v1/open/driver-checkin", new
        {
            factoryId = fac1.Id,
            mheAssetId = asset12345.Id,
            mheTypeId = asset12345.MheTypeId
        })).Content.ReadFromJsonAsync<OpenDriverCheckInResponseDto>(JsonOpts);
        Assert.NotNull(checkIn);

        // 2. User Portal loads Factory 1 26 places and 6 MHE categories
        using var locsReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/locations");
        locsReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        locsReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        var locs = await (await client.SendAsync(locsReq)).Content.ReadFromJsonAsync<List<FactoryLocationDto>>(JsonOpts);
        Assert.Equal(26, locs!.Count);
        Assert.Equal("Pt ware house", locs[0].Name);
        Assert.Equal("ILC H2k - 2", locs[25].Name);
        var pickup = locs.First(l => l.Name == "Bay 7");
        var drop = locs.First(l => l.Name == "Sfo dock");

        // 2a. Verify Factory 2 exposes the exact same 26 places and coordinates (factory selects fleet vehicles only)
        var fac2 = boot.Factories.First(f => f.Code == "2");
        var asset12355 = boot.MheAssets.First(a => a.FactoryId == fac2.Id && a.AssetNumber == "12355");
        using var f2LocsReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/locations");
        f2LocsReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        f2LocsReq.Headers.Add("X-Factory-Id", fac2.Id.ToString());
        var f2Locs = await (await client.SendAsync(f2LocsReq)).Content.ReadFromJsonAsync<List<FactoryLocationDto>>(JsonOpts);
        Assert.Equal(26, f2Locs!.Count);
        var f2Pickup = f2Locs.First(l => l.Name == "Bay 7");
        Assert.Equal(pickup.Latitude, f2Pickup.Latitude, 5);
        Assert.Equal(pickup.Longitude, f2Pickup.Longitude, 5);

        var schedStartF2 = DateTimeOffset.UtcNow.AddHours(4);
        using var f2AvailReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStartF2.ToString("O"))}&durationMinutes=30&mheTypeId={asset12355.MheTypeId}");
        f2AvailReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        f2AvailReq.Headers.Add("X-Factory-Id", fac2.Id.ToString());
        var f2Avail = await (await client.SendAsync(f2AvailReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.Contains(f2Avail!.AvailableVehicles, v => v.AssetNumber == "12355");
        Assert.DoesNotContain(f2Avail.AvailableVehicles, v => v.AssetNumber == "12345");

        // 2b. Scheduled availability search finds both unbooked Forklifts for a future time window
        var schedStart = DateTimeOffset.UtcNow.AddHours(3);
        using var availReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStart.ToString("O"))}&durationMinutes=30&mheTypeId={asset12345.MheTypeId}");
        availReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        availReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        var availDto = await (await client.SendAsync(availReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.NotNull(availDto);
        Assert.True(availDto!.CanSchedule);
        Assert.Equal(2, availDto.NetAvailableVehicleCount);
        Assert.Contains(availDto.AvailableVehicles, v => v.AssetNumber == "12345");
        Assert.Contains(availDto.AvailableVehicles, v => v.AssetNumber == "12346");

        // Booking a scheduled slot reduces free capacity in that scheduled window from 2 -> 1 without occupying drivers right now
        using var schedBookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings");
        schedBookReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        schedBookReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        schedBookReq.Content = JsonContent.Create(new
        {
            mheTypeId = asset12345.MheTypeId,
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
            $"/api/v1/mhe/availability?scheduledStartAt={Uri.EscapeDataString(schedStart.ToString("O"))}&durationMinutes=30&mheTypeId={asset12345.MheTypeId}");
        availAfterSchedReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        availAfterSchedReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        var availAfterSched = await (await client.SendAsync(availAfterSchedReq)).Content.ReadFromJsonAsync<ScheduledAvailabilityResponseDto>(JsonOpts);
        Assert.Equal(1, availAfterSched!.NetAvailableVehicleCount);

        // 3. User books Forklift immediately
        using var bookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings");
        bookReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        bookReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        bookReq.Content = JsonContent.Create(new
        {
            mheTypeId = asset12345.MheTypeId,
            bookingType = "IMMEDIATE",
            estimatedDurationMinutes = 25,
            pickup = new { factoryLocationId = pickup.Id, label = pickup.Name, latitude = pickup.Latitude, longitude = pickup.Longitude },
            drop = new { factoryLocationId = drop.Id, label = drop.Name, latitude = drop.Latitude, longitude = drop.Longitude }
        });
        var createdResp = await client.SendAsync(bookReq);
        Assert.Equal(HttpStatusCode.Created, createdResp.StatusCode);
        var created = await createdResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts);
        Assert.NotNull(created);

        // 3b. User Portal live search map fetches checked-in available Factory 1 vehicles (#12345)
        using var vehReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings/{created!.BookingId}/available-vehicles");
        vehReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        vehReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        var vehResp = await client.SendAsync(vehReq);
        Assert.Equal(HttpStatusCode.OK, vehResp.StatusCode);
        var nearbyVehicles = await vehResp.Content.ReadFromJsonAsync<List<SearchingAvailableVehicleDto>>(JsonOpts);
        Assert.NotNull(nearbyVehicles);
        Assert.Contains(nearbyVehicles!, v => v.AssetNumber == "12345" && v.MheTypeName == "Forklift");

        // 4. Wait up to 8s for DynamicDispatchWorker to push offer to OP-12345
        List<IncomingBookingRequestDto> pending = [];
        for (var attempt = 0; attempt < 25; attempt++)
        {
            using var offerReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/driver/requests/pending");
            offerReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
            offerReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
            offerReq.Headers.Add("X-Driver-Id", checkIn!.DriverId.ToString());
            pending = await (await client.SendAsync(offerReq)).Content.ReadFromJsonAsync<List<IncomingBookingRequestDto>>(JsonOpts) ?? [];
            if (pending.Any(o => o.BookingId == created!.BookingId)) break;
            await Task.Delay(250);
        }
        Assert.Contains(pending, o => o.BookingId == created!.BookingId);

        // 5. Driver accepts booking -> backend allocates MHE #12345 & calculates A* pickup route
        using var acceptReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created!.BookingId}/accept");
        acceptReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        acceptReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        acceptReq.Headers.Add("X-Driver-Id", checkIn!.DriverId.ToString());
        var acceptResp = await client.SendAsync(acceptReq);
        Assert.Equal(HttpStatusCode.OK, acceptResp.StatusCode);
        var accepted = await acceptResp.Content.ReadFromJsonAsync<AcceptBookingResponseDto>(JsonOpts);
        Assert.Equal("12345", accepted!.AllocatedMheAsset.AssetNumber);
        Assert.NotNull(accepted.RouteToPickup);
        Assert.True(accepted.RouteToPickup!.IsAvailable);
        Assert.True(accepted.RouteToPickup.Polyline.Count >= 2);
        Assert.Equal("LEG_TO_PICKUP", accepted.RouteToPickup.LegType);

        // 6. Driver sends GPS sample and marks arrival at Pickup -> backend generates OTP
        using var arrivePickupReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/arrive-pickup");
        arrivePickupReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        arrivePickupReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        arrivePickupReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        arrivePickupReq.Content = JsonContent.Create(new
        {
            latitude = pickup.Latitude,
            longitude = pickup.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = asset12345.Id
        });
        var arrPickupResp = await client.SendAsync(arrivePickupReq);
        Assert.Equal(HttpStatusCode.OK, arrPickupResp.StatusCode);

        // 7. User Portal reads generated Pickup OTP
        using var otpReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/bookings/{created.BookingId}/pickup-otp");
        otpReq.Headers.Add("X-Portal-Role", "USER_PORTAL");
        otpReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        var otpDto = await (await client.SendAsync(otpReq)).Content.ReadFromJsonAsync<UserPickupOtpResponseDto>(JsonOpts);
        Assert.True(otpDto!.OtpAvailable);
        Assert.Equal(6, otpDto.OtpCode!.Length);

        // 8. Driver verifies OTP -> backend transitions status & calculates A* LEG_TO_DESTINATION route
        using var verifyOtpReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/verify-otp");
        verifyOtpReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        verifyOtpReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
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

        // 9. Driver arrives at Drop & completes delivery -> booking COMPLETED & MHE #12345 released
        using var deliverReq = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/driver/bookings/{created.BookingId}/deliver");
        deliverReq.Headers.Add("X-Portal-Role", "DRIVER_PORTAL");
        deliverReq.Headers.Add("X-Factory-Id", fac1.Id.ToString());
        deliverReq.Headers.Add("X-Driver-Id", checkIn.DriverId.ToString());
        deliverReq.Content = JsonContent.Create(new
        {
            latitude = drop.Latitude,
            longitude = drop.Longitude,
            accuracyMeters = 5.0,
            clientTimestampUtc = DateTimeOffset.UtcNow,
            mheAssetId = asset12345.Id
        });
        var deliverResp = await client.SendAsync(deliverReq);
        Assert.Equal(HttpStatusCode.OK, deliverResp.StatusCode);
        var completed = await deliverResp.Content.ReadFromJsonAsync<DeliveryCompletionResponseDto>(JsonOpts);
        Assert.Equal("COMPLETED", completed!.Status);
    }
}
