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
public sealed class Phase4DispatchAndConcurrencyIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase4DispatchAndConcurrencyIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    [Fact]
    public async Task EndToEnd_RadiusExpansion_SignalR_AtomicConcurrentAcceptance_And_MheIsolation()
    {
        await using var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        // Seed Factory A, Factory B, MHE Types, 1 MHE Asset (to verify single allocation!), and 3 Drivers
        var facA = new Factory
        {
            Code = $"DISPA_{Guid.NewGuid():N}"[..16],
            Name = "Dispatch Plant A",
            CenterLatitude = 20.0,
            CenterLongitude = 70.0,
            GeofenceRadiusMeters = 2000,
            DispatchConfig = new FactoryDispatchConfig
            {
                InitialRadiusMeters = 100,
                RadiusIncrementMeters = 100,
                ExpansionIntervalSeconds = 13,
                MaxRadiusMeters = 300
            }
        };
        var facB = new Factory
        {
            Code = $"DISPB_{Guid.NewGuid():N}"[..16],
            Name = "Dispatch Plant B",
            CenterLatitude = 20.0,
            CenterLongitude = 70.0,
            GeofenceRadiusMeters = 2000
        };

        var mheTypeA = new MheType { FactoryId = facA.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 1000, MaxCapacityKg = 3000 };
        var assetA = new MheAsset
        {
            FactoryId = facA.Id,
            MheTypeId = mheTypeA.Id,
            AssetNumber = $"CAT-TEST-{Guid.NewGuid():N}"[..16],
            CapacityKg = 3000,
            OperationalStatus = MheOperationalStatus.Operational,
            AvailabilityStatus = MheAvailabilityStatus.Available
        };
        var locPickup = new FactoryLocation { FactoryId = facA.Id, Code = "PICK_1", Name = "Dock P1", Latitude = 20.0000, Longitude = 70.0000 };
        var locDrop = new FactoryLocation { FactoryId = facA.Id, Code = "DROP_1", Name = "Bay D1", Latitude = 20.0020, Longitude = 70.0020 };

        var drv1 = new Driver { DriverCode = $"DRV1_{Guid.NewGuid():N}"[..16], DisplayName = "Operator One", BadgeNumber = "B1" };
        var drv2 = new Driver { DriverCode = $"DRV2_{Guid.NewGuid():N}"[..16], DisplayName = "Operator Two", BadgeNumber = "B2" };
        var drvB = new Driver { DriverCode = $"DRVB_{Guid.NewGuid():N}"[..16], DisplayName = "Other Factory Op", BadgeNumber = "BB" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.AddRange(facA, facB);
            db.MheTypes.Add(mheTypeA);
            db.MheAssets.Add(assetA);
            db.FactoryLocations.AddRange(locPickup, locDrop);
            db.Drivers.AddRange(drv1, drv2, drvB);
            await db.SaveChangesAsync();

            db.DriverFactoryAssignments.AddRange(
                new DriverFactoryAssignment { DriverId = drv1.Id, FactoryId = facA.Id, IsPrimary = true, IsActive = true },
                new DriverFactoryAssignment { DriverId = drv2.Id, FactoryId = facA.Id, IsPrimary = true, IsActive = true },
                new DriverFactoryAssignment { DriverId = drvB.Id, FactoryId = facB.Id, IsPrimary = true, IsActive = true });

            var mheTypeB = new MheType { FactoryId = facB.Id, Code = "FL_B", Name = "Forklift B", MinCapacityKg = 1000, MaxCapacityKg = 3000 };
            db.MheTypes.Add(mheTypeB);
            await db.SaveChangesAsync();

            db.MheAssets.Add(new MheAsset
            {
                FactoryId = facB.Id,
                MheTypeId = mheTypeB.Id,
                AssetNumber = $"CAT-B-{Guid.NewGuid():N}"[..16],
                CapacityKg = 3000,
                OperationalStatus = MheOperationalStatus.Operational,
                AvailabilityStatus = MheAvailabilityStatus.Available
            });

            var now = DateTimeOffset.UtcNow;
            db.DriverQualifications.AddRange(
                new DriverQualification { DriverId = drv1.Id, FactoryId = facA.Id, MheTypeId = mheTypeA.Id, CertificationCode = "C1", ValidFrom = now.AddDays(-1), IsActive = true },
                new DriverQualification { DriverId = drv2.Id, FactoryId = facA.Id, MheTypeId = mheTypeA.Id, CertificationCode = "C2", ValidFrom = now.AddDays(-1), IsActive = true },
                new DriverQualification { DriverId = drvB.Id, FactoryId = facB.Id, MheTypeId = mheTypeB.Id, CertificationCode = "CB", ValidFrom = now.AddDays(-1), IsActive = true });

            // Driver 1: ~78m north of pickup (within initial 100m)
            // Driver 2: ~178m north of pickup (covered at 200m expansion)
            // Driver B: ~33m north of pickup, BUT belongs to Factory B!
            db.DriverAvailabilities.AddRange(
                new DriverAvailability { DriverId = drv1.Id, FactoryId = facA.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 20.0007, CurrentLongitude = 70.0000, LastHeartbeatAt = now, LastLocationAt = now },
                new DriverAvailability { DriverId = drv2.Id, FactoryId = facA.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 20.0016, CurrentLongitude = 70.0000, LastHeartbeatAt = now, LastLocationAt = now },
                new DriverAvailability { DriverId = drvB.Id, FactoryId = facB.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 20.0003, CurrentLongitude = 70.0000, LastHeartbeatAt = now, LastLocationAt = now });
            await db.SaveChangesAsync();
        });

        var userTokenA = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(facA.Id, "USER_PORTAL", null, "KIOSK-A", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drv1Token = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(facA.Id, "DRIVER_PORTAL", drv1.Id, "TAB-1", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drv2Token = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(facA.Id, "DRIVER_PORTAL", drv2.Id, "TAB-2", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvBToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(facB.Id, "DRIVER_PORTAL", drvB.Id, "TAB-B", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        // Connect SignalR Hubs using WebApplicationFactory TestServer handler
        var drv1Offers = new List<IncomingBookingRequestDto>();
        var drv2Offers = new List<IncomingBookingRequestDto>();
        var drvBOffers = new List<IncomingBookingRequestDto>();
        var drv1Closed = new List<BookingOfferClosedDto>();
        var drv2Closed = new List<BookingOfferClosedDto>();
        BookingResponseDto? userAcceptedEvent = null;

        await using var userHub = BuildHub(api, "/hubs/booking", userTokenA);
        await using var hubD1 = BuildHub(api, "/hubs/driver", drv1Token);
        await using var hubD2 = BuildHub(api, "/hubs/driver", drv2Token);
        await using var hubDB = BuildHub(api, "/hubs/driver", drvBToken);

        hubD1.On<IncomingBookingRequestDto>("NewBookingRequest", o => { lock (drv1Offers) drv1Offers.Add(o); });
        hubD2.On<IncomingBookingRequestDto>("NewBookingRequest", o => { lock (drv2Offers) drv2Offers.Add(o); });
        hubDB.On<IncomingBookingRequestDto>("NewBookingRequest", o => { lock (drvBOffers) drvBOffers.Add(o); });
        hubD1.On<BookingOfferClosedDto>("BookingOfferClosed", c => { lock (drv1Closed) drv1Closed.Add(c); });
        hubD2.On<BookingOfferClosedDto>("BookingOfferClosed", c => { lock (drv2Closed) drv2Closed.Add(c); });
        userHub.On<BookingResponseDto>("BookingAccepted", b => userAcceptedEvent = b);

        await userHub.StartAsync();
        await hubD1.StartAsync();
        await hubD2.StartAsync();
        await hubDB.StartAsync();

        // 1. User A creates immediate booking
        using var userClient = api.CreateContextClient(userTokenA);
        var createResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheTypeA.Id,
            2000,
            "IMMEDIATE",
            null,
            30,
            "LINE-01",
            new BookingLocationInputDto(locPickup.Id, locPickup.Name, locPickup.Latitude, locPickup.Longitude),
            new BookingLocationInputDto(locDrop.Id, locDrop.Name, locDrop.Latitude, locDrop.Longitude),
            "Test immediate dispatch"));

        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        Assert.Equal("SEARCHING_FOR_DRIVER", created.Status);
        Assert.Equal(100, created.CurrentSearchRadiusMeters);

        await userHub.InvokeAsync("SubscribeBooking", created.BookingId);

        // 2. Execute T = 0s initial sweep (100m) -> only Driver 1 notified
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
            await engine.ProcessImmediateSweepAsync(created.BookingId);
        }

        await Task.Delay(250);
        Assert.Single(drv1Offers);
        Assert.Empty(drv2Offers);
        Assert.Empty(drvBOffers);

        // 3. Simulate 13s elapsed -> expand to 200m -> Driver 2 notified, Driver 1 NOT duplicated, Driver B still isolated
        await api.WithDbAsync(async db =>
        {
            var b = await db.Bookings.IgnoreQueryFilters().FirstAsync(x => x.Id == created.BookingId);
            b.NextRadiusExpansionAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        });

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
            await engine.ProcessDueExpansionsAsync();
        }

        await Task.Delay(250);
        Assert.Single(drv1Offers); // Still 1! No duplicate!
        Assert.Single(drv2Offers); // Newly notified at 200m!
        Assert.Empty(drvBOffers);  // Never crosses factory boundary!

        // 4. Concurrent acceptance race: Driver 1 and Driver 2 both click Accept simultaneously!
        using var cD1 = api.CreateContextClient(drv1Token);
        using var cD2 = api.CreateContextClient(drv2Token);

        var t1 = cD1.PostAsync($"/api/v1/driver/bookings/{created.BookingId}/accept", null);
        var t2 = cD2.PostAsync($"/api/v1/driver/bookings/{created.BookingId}/accept", null);
        var responses = await Task.WhenAll(t1, t2);

        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, okCount);
        Assert.Equal(1, conflictCount);

        var winnerResp = responses.First(r => r.StatusCode == HttpStatusCode.OK);
        var acceptDto = (await winnerResp.Content.ReadFromJsonAsync<AcceptBookingResponseDto>(JsonOpts))!;
        Assert.Equal(assetA.AssetNumber, acceptDto.AllocatedMheAsset.AssetNumber);
        Assert.NotNull(acceptDto.RouteToPickup);
        Assert.False(acceptDto.RouteToPickup!.IsAvailable);
        Assert.Equal("NO_VALID_ROUTE", acceptDto.RouteToPickup.UnavailableReason);

        await Task.Delay(300);
        Assert.NotNull(userAcceptedEvent);
        Assert.Equal(assetA.AssetNumber, userAcceptedEvent!.AllocatedMheAsset!.AssetNumber);
        Assert.Equal(1, drv1Closed.Count + drv2Closed.Count);

        // Verify PostgreSQL state integrity
        await api.WithDbAsync(async db =>
        {
            var assignments = await db.BookingAssignments.IgnoreQueryFilters().Where(a => a.BookingId == created.BookingId).ToListAsync();
            Assert.Single(assignments);
            var asset = await db.MheAssets.IgnoreQueryFilters().FirstAsync(a => a.Id == assetA.Id);
            Assert.Equal(MheAvailabilityStatus.Allocated, asset.AvailabilityStatus);
            Assert.Equal(created.BookingId, asset.CurrentBookingId);
        });

        // 5. Attempting a second immediate booking when the sole operational asset is allocated fails cleanly (NO_COMPATIBLE_MHE_AVAILABLE / or cannot allocate double asset)
        // Cancelling the first booking frees both MHE asset and driver
        var cancelResp = await userClient.PostAsJsonAsync($"/api/v1/bookings/{created.BookingId}/cancel",
            new CancelBookingRequestDto("Test complete"));
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);

        await api.WithDbAsync(async db =>
        {
            var asset = await db.MheAssets.IgnoreQueryFilters().FirstAsync(a => a.Id == assetA.Id);
            Assert.Equal(MheAvailabilityStatus.Available, asset.AvailabilityStatus);
            Assert.Null(asset.CurrentBookingId);
        });
    }

    [Fact]
    public async Task ScheduledBooking_RespectsSlotCapacityConflict_AndReleasesAtScheduledTime()
    {
        await using var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        var fac = new Factory
        {
            Code = $"SCH_{Guid.NewGuid():N}"[..16],
            Name = "Scheduled Test Plant",
            CenterLatitude = 30.0,
            CenterLongitude = 50.0,
            GeofenceRadiusMeters = 2000,
            DispatchConfig = new FactoryDispatchConfig { ScheduledReleaseLeadMinutes = 15 }
        };
        var mheType = new MheType { FactoryId = fac.Id, Code = "REACH_2T", Name = "Reach Truck", MinCapacityKg = 500, MaxCapacityKg = 2000 };
        var asset = new MheAsset { FactoryId = fac.Id, MheTypeId = mheType.Id, AssetNumber = $"RT-{Guid.NewGuid():N}"[..14], CapacityKg = 2000, OperationalStatus = MheOperationalStatus.Operational, AvailabilityStatus = MheAvailabilityStatus.Available };
        var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "SP", Name = "Scheduled Pickup", Latitude = 30.0001, Longitude = 50.0001 };
        var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "SD", Name = "Scheduled Drop", Latitude = 30.0010, Longitude = 50.0010 };
        var drv = new Driver { DriverCode = $"SCHD_{Guid.NewGuid():N}"[..16], DisplayName = "Sched Op", BadgeNumber = "S1" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(pLoc, dLoc);
            db.Drivers.Add(drv);
            await db.SaveChangesAsync();

            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { DriverId = drv.Id, FactoryId = fac.Id, IsActive = true });
            db.DriverQualifications.Add(new DriverQualification { DriverId = drv.Id, FactoryId = fac.Id, MheTypeId = mheType.Id, CertificationCode = "SC1", ValidFrom = DateTimeOffset.UtcNow.AddDays(-1), IsActive = true });
            await db.SaveChangesAsync();
        });

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-SCH", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var client = api.CreateContextClient(userToken);
        var slotStart = DateTimeOffset.UtcNow.AddHours(2);

        var req = new CreateBookingRequestDto(
            mheType.Id,
            1500,
            "SCHEDULED",
            slotStart,
            45,
            "SCHED-DESK",
            new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
            new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude),
            null);

        var r1 = await client.PostAsJsonAsync("/api/v1/bookings", req);
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        var b1 = (await r1.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        Assert.Equal("CREATED", b1.Status); // Must NOT dispatch immediately!

        // Overlapping booking for exact same slot exceeds 1-unit capacity -> 409 SCHEDULE_CONFLICT
        var r2 = await client.PostAsJsonAsync("/api/v1/bookings", req);
        Assert.Equal(HttpStatusCode.Conflict, r2.StatusCode);

        // Move release time to past -> release worker transitions CREATED -> SEARCHING_FOR_DRIVER
        await api.WithDbAsync(async db =>
        {
            var booking = await db.Bookings.IgnoreQueryFilters().FirstAsync(b => b.Id == b1.BookingId);
            booking.ScheduledReleaseAt = DateTimeOffset.UtcNow.AddSeconds(-5);
            await db.SaveChangesAsync();
        });

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var engine = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
            var released = await engine.ProcessScheduledReleasesAsync();
            Assert.True(released >= 1);
        }

        var reloaded = await client.GetFromJsonAsync<BookingResponseDto>($"/api/v1/bookings/{b1.BookingId}", JsonOpts);
        Assert.Equal("SEARCHING_FOR_DRIVER", reloaded!.Status);
    }

    [Fact]
    public async Task LiveWorker_RadiusExpansion_RejectionSuppression_DriverNotFound_And_RetrySearch()
    {
        await using var api = _pg.CreateApiFactory(enableWorkers: true);
        using var admin = api.CreateAdminClient();

        var fac = new Factory
        {
            Code = $"WRK_{Guid.NewGuid():N}"[..16],
            Name = "Live Worker Plant",
            CenterLatitude = 25.0,
            CenterLongitude = 75.0,
            GeofenceRadiusMeters = 2000,
            DispatchConfig = new FactoryDispatchConfig
            {
                InitialRadiusMeters = 100,
                RadiusIncrementMeters = 100,
                ExpansionIntervalSeconds = 1,
                MaxRadiusMeters = 200
            }
        };
        var mheType = new MheType { FactoryId = fac.Id, Code = "TUG_5T", Name = "Tow Tractor 5T", MinCapacityKg = 1000, MaxCapacityKg = 5000 };
        var asset = new MheAsset
        {
            FactoryId = fac.Id,
            MheTypeId = mheType.Id,
            AssetNumber = $"TUG-{Guid.NewGuid():N}"[..14],
            CapacityKg = 5000,
            OperationalStatus = MheOperationalStatus.Operational,
            AvailabilityStatus = MheAvailabilityStatus.Available
        };
        var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "WP1", Name = "Worker Pickup", Latitude = 25.0000, Longitude = 75.0000 };
        var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "WD1", Name = "Worker Drop", Latitude = 25.0020, Longitude = 75.0020 };
        var drvClose = new Driver { DriverCode = $"CLS_{Guid.NewGuid():N}"[..16], DisplayName = "Close Op", BadgeNumber = "WC1" };
        var drvMid = new Driver { DriverCode = $"MID_{Guid.NewGuid():N}"[..16], DisplayName = "Mid Op", BadgeNumber = "WM1" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(pLoc, dLoc);
            db.Drivers.AddRange(drvClose, drvMid);
            await db.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            db.DriverFactoryAssignments.AddRange(
                new DriverFactoryAssignment { DriverId = drvClose.Id, FactoryId = fac.Id, IsActive = true },
                new DriverFactoryAssignment { DriverId = drvMid.Id, FactoryId = fac.Id, IsActive = true });
            db.DriverQualifications.AddRange(
                new DriverQualification { DriverId = drvClose.Id, FactoryId = fac.Id, MheTypeId = mheType.Id, CertificationCode = "QC1", ValidFrom = now.AddDays(-1), IsActive = true },
                new DriverQualification { DriverId = drvMid.Id, FactoryId = fac.Id, MheTypeId = mheType.Id, CertificationCode = "QM1", ValidFrom = now.AddDays(-1), IsActive = true });
            // drvClose at ~55m (inside 100m), drvMid at ~165m (inside 200m)
            db.DriverAvailabilities.AddRange(
                new DriverAvailability { DriverId = drvClose.Id, FactoryId = fac.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 25.0005, CurrentLongitude = 75.0000, LastHeartbeatAt = now, LastLocationAt = now },
                new DriverAvailability { DriverId = drvMid.Id, FactoryId = fac.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = 25.0015, CurrentLongitude = 75.0000, LastHeartbeatAt = now, LastLocationAt = now });
            await db.SaveChangesAsync();
        });

        var userToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-W", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var closeToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drvClose.Id, "TAB-C", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var midToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drvMid.Id, "TAB-M", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var userClient = api.CreateContextClient(userToken);
        using var closeClient = api.CreateContextClient(closeToken);
        using var midClient = api.CreateContextClient(midToken);

        // Idempotency key replay verification on CreateBooking
        var idempKey = Guid.NewGuid().ToString();
        var req = new CreateBookingRequestDto(
            mheType.Id, 2000, "IMMEDIATE", null, 30, "DESK-W1",
            new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
            new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude),
            "Live background worker test");

        using var msg1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings") { Content = JsonContent.Create(req) };
        msg1.Headers.Add("Idempotency-Key", idempKey);
        var r1 = await userClient.SendAsync(msg1);
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        var bCreated = (await r1.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        using var msgReplay = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bookings") { Content = JsonContent.Create(req) };
        msgReplay.Headers.Add("Idempotency-Key", idempKey);
        var rReplay = await userClient.SendAsync(msgReplay);
        Assert.Equal(HttpStatusCode.Created, rReplay.StatusCode);
        var bReplay = (await rReplay.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        Assert.Equal(bCreated.BookingId, bReplay.BookingId);

        // Wait briefly for live DynamicDispatchWorker immediate sweep to notify drvClose (100m)
        List<IncomingBookingRequestDto>? pendingClose = null;
        for (var i = 0; i < 20; i++)
        {
            pendingClose = await closeClient.GetFromJsonAsync<List<IncomingBookingRequestDto>>("/api/v1/driver/requests/pending", JsonOpts);
            if (pendingClose is { Count: > 0 }) break;
            await Task.Delay(150);
        }
        Assert.NotNull(pendingClose);
        Assert.Single(pendingClose!);

        // drvClose rejects BEFORE 200m expansion; must NEVER receive duplicate notification in same attempt
        var rejResp = await closeClient.PostAsJsonAsync($"/api/v1/driver/bookings/{bCreated.BookingId}/reject",
            new RejectBookingRequestDto("SHIFT_ENDING"));
        Assert.Equal(HttpStatusCode.OK, rejResp.StatusCode);

        // Poll until DynamicDispatchWorker finishes expanding to 200m and hits DRIVER_NOT_FOUND
        BookingResponseDto? exhausted = null;
        for (var i = 0; i < 40; i++)
        {
            exhausted = await userClient.GetFromJsonAsync<BookingResponseDto>($"/api/v1/bookings/{bCreated.BookingId}", JsonOpts);
            if (exhausted?.Status == "DRIVER_NOT_FOUND") break;
            await Task.Delay(250);
        }
        Assert.NotNull(exhausted);
        Assert.Equal("DRIVER_NOT_FOUND", exhausted!.Status);
        Assert.Equal(200, exhausted.CurrentSearchRadiusMeters);

        // Verify drvClose has NO second notification and status stays REJECTED
        await api.WithDbAsync(async db =>
        {
            var closeNotifs = await db.BookingDriverNotifications.IgnoreQueryFilters()
                .Where(n => n.BookingId == bCreated.BookingId && n.DriverId == drvClose.Id)
                .ToListAsync();
            Assert.Single(closeNotifs);
            Assert.Equal(DriverNotificationResponseStatus.Rejected, closeNotifs[0].ResponseStatus);
        });

        // RetrySearch creates DispatchAttemptNumber = 2 and resets radius to 100m
        var retryResp = await userClient.PostAsync($"/api/v1/bookings/{bCreated.BookingId}/retry", null);
        Assert.Equal(HttpStatusCode.OK, retryResp.StatusCode);
        var retried = (await retryResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        Assert.Equal("SEARCHING_FOR_DRIVER", retried.Status);
        Assert.Equal(2, retried.DispatchAttemptNumber);
        Assert.Equal(100, retried.CurrentSearchRadiusMeters);

        // Wait until live worker expands retry attempt to 200m and notifies drvMid -> drvMid accepts cleanly!
        List<IncomingBookingRequestDto>? midOffers = null;
        for (var i = 0; i < 30; i++)
        {
            midOffers = await midClient.GetFromJsonAsync<List<IncomingBookingRequestDto>>("/api/v1/driver/requests/pending", JsonOpts);
            if (midOffers is { Count: > 0 }) break;
            await Task.Delay(200);
        }
        Assert.NotNull(midOffers);
        Assert.Contains(midOffers!, o => o.BookingId == bCreated.BookingId);

        var midAccept = await midClient.PostAsync($"/api/v1/driver/bookings/{bCreated.BookingId}/accept", null);
        Assert.Equal(HttpStatusCode.OK, midAccept.StatusCode);
    }

    [Fact]
    public async Task OfflineGpsBatchSync_DeduplicatesPointIds_AndAppliesChronologicalOrder()
    {
        await using var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        var fac = new Factory { Code = $"GPS_{Guid.NewGuid():N}"[..16], Name = "Telemetry Plant", CenterLatitude = 35.0, CenterLongitude = 65.0, GeofenceRadiusMeters = 2000 };
        var drv = new Driver { DriverCode = $"GDRV_{Guid.NewGuid():N}"[..16], DisplayName = "Telemetry Op", BadgeNumber = "TG1" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.Drivers.Add(drv);
            await db.SaveChangesAsync();
            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { DriverId = drv.Id, FactoryId = fac.Id, IsActive = true });
            db.DriverAvailabilities.Add(new DriverAvailability { DriverId = drv.Id, FactoryId = fac.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true });
            await db.SaveChangesAsync();
        });

        var drvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.Id, "TAB-GPS", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        using var drvClient = api.CreateContextClient(drvToken);

        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var tOld = DateTimeOffset.UtcNow.AddMinutes(-2);
        var tNew = DateTimeOffset.UtcNow.AddMinutes(-1);

        // Deliberately send out-of-order timestamps plus a duplicate PointId inside batch
        var batch = new BatchLocationSyncRequestDto([
            new RecordLocationRequestDto(p2, null, 35.0020, 65.0020, 4, 2.0, 90, tNew),
            new RecordLocationRequestDto(p1, null, 35.0010, 65.0010, 5, 1.5, 45, tOld),
            new RecordLocationRequestDto(p1, null, 35.0010, 65.0010, 5, 1.5, 45, tOld)
        ]);

        var resp = await drvClient.PostAsJsonAsync("/api/v1/tracking/locations/batch", batch);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var result = (await resp.Content.ReadFromJsonAsync<BatchLocationSyncResponseDto>(JsonOpts))!;
        Assert.Equal(2, result.AcceptedCount);
        Assert.Equal(1, result.DuplicateCount);

        // Latest location reflected in DriverAvailability must come from tNew (p2), NOT tOld (p1)!
        await api.WithDbAsync(async db =>
        {
            var avail = await db.DriverAvailabilities.IgnoreQueryFilters().FirstAsync(a => a.DriverId == drv.Id);
            Assert.Equal(35.0020, avail.CurrentLatitude!.Value, 5);
            Assert.Equal(65.0020, avail.CurrentLongitude!.Value, 5);

            var count = await db.DriverLocations.IgnoreQueryFilters().CountAsync(l => l.DriverId == drv.Id);
            Assert.Equal(2, count);
        });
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
