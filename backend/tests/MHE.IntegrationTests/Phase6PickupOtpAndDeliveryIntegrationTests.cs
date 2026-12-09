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
public sealed class Phase6PickupOtpAndDeliveryIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase6PickupOtpAndDeliveryIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    private sealed record SeededScenario(
        MheApiFactory Api,
        Factory Factory,
        Factory ForeignFactory,
        MheType MheType,
        MheAsset Asset,
        FactoryLocation Pickup,
        FactoryLocation Drop,
        Driver Driver,
        Driver ForeignDriver,
        string UserToken,
        string SecondUserToken,
        string DriverToken,
        string ForeignUserToken,
        string ForeignDriverToken);

    private async Task<SeededScenario> CreateSeededScenarioAsync(
        bool requireEmployeeDeliveryConfirmation = false,
        int otpMaxAttempts = 3,
        int otpTtlSeconds = 300,
        int resendCooldownSeconds = 5,
        double pickupGeofenceMeters = 35.0,
        double deliveryGeofenceMeters = 35.0)
    {
        var api = _pg.CreateApiFactory(enableWorkers: false);
        using var admin = api.CreateAdminClient();

        var fac = new Factory
        {
            Code = $"P6_{Guid.NewGuid():N}"[..16],
            Name = "Phase 6 Verification Factory",
            CenterLatitude = 22.0010,
            CenterLongitude = 72.0010,
            GeofenceRadiusMeters = 3000,
            DispatchConfig = new FactoryDispatchConfig
            {
                InitialRadiusMeters = 200,
                RadiusIncrementMeters = 200,
                ExpansionIntervalSeconds = 15,
                MaxRadiusMeters = 2000,
                OtpTtlSeconds = otpTtlSeconds,
                OtpMaxAttempts = otpMaxAttempts,
                OtpResendCooldownSeconds = resendCooldownSeconds,
                OtpLockoutSeconds = 300,
                PickupGeofenceRadiusMeters = pickupGeofenceMeters,
                DeliveryGeofenceRadiusMeters = deliveryGeofenceMeters,
                ArrivalMaxGpsAccuracyMeters = 30.0,
                ArrivalMaxGpsAgeSeconds = 30.0,
                RequireEmployeeDeliveryConfirmation = requireEmployeeDeliveryConfirmation
            }
        };

        var foreignFactory = new Factory
        {
            Code = $"F6_{Guid.NewGuid():N}"[..16],
            Name = "Foreign Plant 6",
            CenterLatitude = 30.0,
            CenterLongitude = 80.0,
            GeofenceRadiusMeters = 2000
        };

        var mheType = new MheType
        {
            FactoryId = fac.Id,
            Code = "FL_3T",
            Name = "Forklift 3T",
            MinCapacityKg = 500,
            MaxCapacityKg = 3000,
            DefaultSpeedMps = 4.0
        };

        var asset = new MheAsset
        {
            FactoryId = fac.Id,
            MheTypeId = mheType.Id,
            AssetNumber = $"MHE-P6-{Guid.NewGuid():N}"[..15],
            CapacityKg = 3000,
            OperationalStatus = MheOperationalStatus.Operational,
            AvailabilityStatus = MheAvailabilityStatus.Available
        };

        var locPickup = new FactoryLocation { FactoryId = fac.Id, Code = "P6_PICK", Name = "Bay N2", Latitude = 22.0010, Longitude = 72.0000 };
        var locDrop = new FactoryLocation { FactoryId = fac.Id, Code = "P6_DROP", Name = "Bay N4", Latitude = 22.0030, Longitude = 72.0000 };

        var n1 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN1", Name = "South Gate", Latitude = 22.0000, Longitude = 72.0000 };
        var n2 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN2", Name = "Pickup Bay", Latitude = 22.0010, Longitude = 72.0000 };
        var n3 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN3", Name = "Mid Corridor", Latitude = 22.0020, Longitude = 72.0000 };
        var n4 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "RN4", Name = "Drop Bay", Latitude = 22.0030, Longitude = 72.0000 };

        var e12 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "E12", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e23 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n2.Id, EndNodeId = n3.Id, EdgeCode = "E23", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };
        var e34 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n3.Id, EndNodeId = n4.Id, EdgeCode = "E34", DistanceMeters = 111.2, SpeedLimitMps = 4.0, RoadStatus = RoadStatus.Open };

        var driver = new Driver { DriverCode = $"P6D_{Guid.NewGuid():N}"[..16], DisplayName = "Phase6 Driver", BadgeNumber = "D61" };
        var foreignDriver = new Driver { DriverCode = $"F6D_{Guid.NewGuid():N}"[..16], DisplayName = "Foreign Driver", BadgeNumber = "FD61" };

        await api.WithDbAsync(async db =>
        {
            db.Factories.AddRange(fac, foreignFactory);
            db.MheTypes.Add(mheType);
            db.MheAssets.Add(asset);
            db.FactoryLocations.AddRange(locPickup, locDrop);
            db.FactoryRoadNodes.AddRange(n1, n2, n3, n4);
            db.FactoryRoadEdges.AddRange(e12, e23, e34);
            db.Drivers.AddRange(driver, foreignDriver);
            db.DriverFactoryAssignments.AddRange(
                new DriverFactoryAssignment { FactoryId = fac.Id, DriverId = driver.Id, IsPrimary = true, IsActive = true },
                new DriverFactoryAssignment { FactoryId = foreignFactory.Id, DriverId = foreignDriver.Id, IsPrimary = true, IsActive = true });
            db.DriverQualifications.Add(new DriverQualification
            {
                FactoryId = fac.Id,
                DriverId = driver.Id,
                MheTypeId = mheType.Id,
                CertificationCode = "CERT-P6-1",
                ValidFrom = DateTimeOffset.UtcNow.AddDays(-5),
                IsActive = true
            });
            db.DriverAvailabilities.Add(new DriverAvailability
            {
                FactoryId = fac.Id,
                DriverId = driver.Id,
                Status = DriverAvailabilityStatus.Available,
                IsOnline = true,
                CurrentLatitude = 22.0000,
                CurrentLongitude = 72.0000,
                LastLocationAt = DateTimeOffset.UtcNow,
                LastHeartbeatAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync();
        });

        async Task<string> ProvisionAsync(Guid fId, string type, Guid? drvId, string code)
        {
            var resp = await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
                new ProvisionTokenRequestDto(fId, type, drvId, code, 24));
            resp.EnsureSuccessStatusCode();
            var dto = await resp.Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts);
            return dto!.Token;
        }

        var userToken = await ProvisionAsync(fac.Id, "USER_PORTAL", null, "KIOSK-P6-A");
        var secondUserToken = await ProvisionAsync(fac.Id, "USER_PORTAL", null, "KIOSK-P6-B");
        var driverToken = await ProvisionAsync(fac.Id, "DRIVER_PORTAL", driver.Id, "TAB-P6-1");
        var foreignUserToken = await ProvisionAsync(foreignFactory.Id, "USER_PORTAL", null, "KIOSK-FOREIGN");
        var foreignDriverToken = await ProvisionAsync(foreignFactory.Id, "DRIVER_PORTAL", foreignDriver.Id, "TAB-FOREIGN");

        return new SeededScenario(
            api, fac, foreignFactory, mheType, asset, locPickup, locDrop,
            driver, foreignDriver, userToken, secondUserToken, driverToken, foreignUserToken, foreignDriverToken);
    }

    private static async Task<BookingResponseDto> CreateAndAcceptBookingAsync(SeededScenario s)
    {
        using var userClient = s.Api.CreateContextClient(s.UserToken);
        using var driverClient = s.Api.CreateContextClient(s.DriverToken);

        var createResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            s.MheType.Id, 2000m, "IMMEDIATE", null, 30, "LINE-6",
            new BookingLocationInputDto(s.Pickup.Id, s.Pickup.Name, s.Pickup.Latitude, s.Pickup.Longitude),
            new BookingLocationInputDto(s.Drop.Id, s.Drop.Name, s.Drop.Latitude, s.Drop.Longitude),
            "Phase 6 verification test"));
        createResp.EnsureSuccessStatusCode();
        var booking = (await createResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        await using (var scope = s.Api.Services.CreateAsyncScope())
        {
            var dispatch = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
            await dispatch.ProcessImmediateSweepAsync(booking.BookingId, CancellationToken.None);
        }

        var acceptResp = await driverClient.PostAsync($"/api/v1/driver/bookings/{booking.BookingId}/accept", null);
        acceptResp.EnsureSuccessStatusCode();
        return (await userClient.GetFromJsonAsync<BookingResponseDto>($"/api/v1/bookings/{booking.BookingId}", JsonOpts))!;
    }

    [Fact]
    public async Task FullLifecycle_AutoConfirm_GeofenceOtpStorageSecurity_DestinationAStar_AndCompletion()
    {
        var s = await CreateSeededScenarioAsync(requireEmployeeDeliveryConfirmation: false);
        await using var _ = s.Api;

        using var userClient = s.Api.CreateContextClient(s.UserToken);
        using var otherUserClient = s.Api.CreateContextClient(s.SecondUserToken);
        using var driverClient = s.Api.CreateContextClient(s.DriverToken);

        var booking = await CreateAndAcceptBookingAsync(s);

        // Connect User SignalR BookingHub to capture real-time OTP, verification & destination route events
        PickupOtpGeneratedEventDto? receivedUserOtpEvent = null;
        RouteDetailsDto? receivedDestRouteEvent = null;
        DeliveryCompletedEventDto? receivedCompletedEvent = null;
        var otpSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var routeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var userHub = new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/booking", opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(s.UserToken);
                opts.HttpMessageHandlerFactory = _ => s.Api.Server.CreateHandler();
            })
            .Build();

        userHub.On<PickupOtpGeneratedEventDto>("PickupOtpGenerated", ev =>
        {
            receivedUserOtpEvent = ev;
            otpSignal.TrySetResult();
        });
        userHub.On<RouteDetailsDto>("DestinationRouteAvailable", r =>
        {
            receivedDestRouteEvent = r;
            routeSignal.TrySetResult();
        });
        userHub.On<DeliveryCompletedEventDto>("DeliveryCompleted", ev =>
        {
            receivedCompletedEvent = ev;
            completeSignal.TrySetResult();
        });

        await userHub.StartAsync();
        await userHub.InvokeAsync("SubscribeBooking", booking.BookingId);

        // Connect Driver SignalR DriverHub to guarantee driver hub NEVER receives PickupOtpGenerated
        var driverReceivedPlainOtp = false;
        await using var driverHub = new HubConnectionBuilder()
            .WithUrl("http://localhost/hubs/driver", opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(s.DriverToken);
                opts.HttpMessageHandlerFactory = _ => s.Api.Server.CreateHandler();
            })
            .Build();
        driverHub.On<JsonElement>("PickupOtpGenerated", _ => driverReceivedPlainOtp = true);
        await driverHub.StartAsync();

        // 1. Start pickup route -> EN_ROUTE_TO_PICKUP
        var startResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/start-pickup-route", new StartPickupRouteRequestDto());
        startResp.EnsureSuccessStatusCode();
        var startedDto = await startResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts);
        Assert.Equal("EN_ROUTE_TO_PICKUP", startedDto!.Status);

        // 2. Reject stale, inaccurate, MHE mismatch, and out-of-geofence arrival
        var staleResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude, s.Pickup.Longitude, 5.0, DateTimeOffset.UtcNow.AddSeconds(-90)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, staleResp.StatusCode);

        var poorAccResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude, s.Pickup.Longitude, 85.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, poorAccResp.StatusCode);

        var wrongMheResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude, s.Pickup.Longitude, 5.0, DateTimeOffset.UtcNow, Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Conflict, wrongMheResp.StatusCode);

        var farResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(22.0050, 72.0050, 5.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, farResp.StatusCode);

        // 3. Valid arrival at pickup inside geofence -> OTP_PENDING
        var arriveResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude + 0.00005, s.Pickup.Longitude, 5.0, DateTimeOffset.UtcNow));
        arriveResp.EnsureSuccessStatusCode();
        var arriveJson = await arriveResp.Content.ReadAsStringAsync();
        var arriveDto = JsonSerializer.Deserialize<ArriveAtPickupResponseDto>(arriveJson, JsonOpts)!;
        Assert.Equal("OTP_PENDING", arriveDto.Status);

        await Task.WhenAny(otpSignal.Task, Task.Delay(3000));
        Assert.NotNull(receivedUserOtpEvent);
        var plainOtp = receivedUserOtpEvent!.OtpCode;
        Assert.Matches(@"^\d{6}$", plainOtp);
        Assert.DoesNotContain(plainOtp, arriveJson); // Never in driver response!

        await Task.Delay(150);
        Assert.False(driverReceivedPlainOtp); // Never emitted to DriverHub!

        // 4. Verify security boundaries: Driver & different kiosk user cannot read OTP; User Portal CAN read OTP
        var driverGetOtpResp = await driverClient.GetAsync($"/api/v1/bookings/{booking.BookingId}/pickup-otp");
        Assert.Equal(HttpStatusCode.Forbidden, driverGetOtpResp.StatusCode);

        var otherUserGetOtpResp = await otherUserClient.GetAsync($"/api/v1/bookings/{booking.BookingId}/pickup-otp");
        Assert.Equal(HttpStatusCode.Forbidden, otherUserGetOtpResp.StatusCode);

        var driverBookingResp = await driverClient.GetFromJsonAsync<BookingResponseDto>($"/api/v1/bookings/{booking.BookingId}", JsonOpts);
        Assert.Null(driverBookingResp!.PickupOtpForUserOnly);

        var userOtpDto = await userClient.GetFromJsonAsync<UserPickupOtpResponseDto>($"/api/v1/bookings/{booking.BookingId}/pickup-otp", JsonOpts);
        Assert.True(userOtpDto!.OtpAvailable);
        Assert.Equal(plainOtp, userOtpDto.OtpCode);

        // 5. Verify zero plaintext OTP in DB tables (delivery_otps, audit_logs, notifications)
        await s.Api.WithDbAsync(async db =>
        {
            var dbOtp = await db.DeliveryOtps.IgnoreQueryFilters().FirstAsync(o => o.BookingId == booking.BookingId);
            Assert.NotEqual(plainOtp, dbOtp.OtpHash);
            Assert.NotEqual(plainOtp, dbOtp.OtpSalt);
            Assert.DoesNotContain(plainOtp, dbOtp.OtpHash);

            var notifPayloads = await db.Notifications.IgnoreQueryFilters().Where(n => n.BookingId == booking.BookingId).Select(n => n.PayloadJson).ToListAsync();
            Assert.All(notifPayloads, json => Assert.DoesNotContain(plainOtp, json));

            var auditMeta = await db.AuditLogs.IgnoreQueryFilters().Where(a => a.EntityId == booking.BookingId.ToString()).Select(a => a.MetadataJson).ToListAsync();
            Assert.All(auditMeta, m => Assert.DoesNotContain(plainOtp, m ?? string.Empty));
        });

        // 6. Verify OTP -> advances OTP_PENDING -> PICKUP_VERIFIED -> EN_ROUTE_TO_DESTINATION & creates A* LEG_TO_DESTINATION route
        var verifyResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(plainOtp, s.Pickup.Latitude, s.Pickup.Longitude, 4.0, DateTimeOffset.UtcNow));
        verifyResp.EnsureSuccessStatusCode();
        var verifyDto = await verifyResp.Content.ReadFromJsonAsync<VerifyPickupOtpResponseDto>(JsonOpts);
        Assert.Equal("EN_ROUTE_TO_DESTINATION", verifyDto!.Status);
        Assert.NotNull(verifyDto.DestinationRoute);
        Assert.Equal("LEG_TO_DESTINATION", verifyDto.DestinationRoute!.LegType);
        Assert.True(verifyDto.DestinationRoute.IsAvailable);
        Assert.True(verifyDto.DestinationRoute.TotalDistanceMeters > 100);

        await Task.WhenAny(routeSignal.Task, Task.Delay(3000));
        Assert.NotNull(receivedDestRouteEvent);
        Assert.Equal("LEG_TO_DESTINATION", receivedDestRouteEvent!.LegType);

        // Single-use check: replay after verification must fail with 409
        var replayResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(plainOtp, s.Pickup.Latitude, s.Pickup.Longitude, 4.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);

        // 7. Reject destination arrival & completion when outside delivery geofence
        var farDropResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(22.0010, 72.0000, 5.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, farDropResp.StatusCode);

        // 8. Complete delivery inside drop geofence (RequireEmployeeDeliveryConfirmation = false -> auto-completes)
        var deliverResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(s.Drop.Latitude + 0.00004, s.Drop.Longitude, 5.0, DateTimeOffset.UtcNow, s.Asset.Id, "Unloaded safely"));
        deliverResp.EnsureSuccessStatusCode();
        var deliverDto = await deliverResp.Content.ReadFromJsonAsync<DeliveryCompletionResponseDto>(JsonOpts);
        Assert.Equal("COMPLETED", deliverDto!.Status);
        Assert.False(deliverDto.AwaitingEmployeeConfirmation);

        // Duplicate delivery submission rejected with 409
        var dupDeliverResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(s.Drop.Latitude, s.Drop.Longitude, 5.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Conflict, dupDeliverResp.StatusCode);

        await Task.WhenAny(completeSignal.Task, Task.Delay(3000));
        Assert.NotNull(receivedCompletedEvent);

        // Verify PostgreSQL persisted verifications, freed driver, freed MHE asset, and closed tracking session
        await s.Api.WithDbAsync(async db =>
        {
            var stages = await db.DeliveryVerifications.IgnoreQueryFilters()
                .Where(v => v.BookingId == booking.BookingId)
                .Select(v => v.VerificationStage)
                .ToListAsync();
            Assert.Contains(VerificationStage.Pickup, stages);
            Assert.Contains(VerificationStage.Delivery, stages);

            var drv = await db.DriverAvailabilities.IgnoreQueryFilters().FirstAsync(d => d.DriverId == s.Driver.Id);
            Assert.Equal(DriverAvailabilityStatus.Available, drv.Status);
            Assert.Null(drv.CurrentBookingId);

            var assetDb = await db.MheAssets.IgnoreQueryFilters().FirstAsync(a => a.Id == s.Asset.Id);
            Assert.Equal(MheAvailabilityStatus.Available, assetDb.AvailabilityStatus);
            Assert.Null(assetDb.CurrentBookingId);

            var sess = await db.TrackingSessions.IgnoreQueryFilters().FirstAsync(ts => ts.BookingId == booking.BookingId);
            Assert.Equal(TrackingSessionStatus.Closed, sess.SessionStatus);
            Assert.NotNull(sess.EndedAt);
        });
    }

    [Fact]
    public async Task OtpResendCooldown_InvalidatesPreviousOtp_BruteForceLocks_ExpiryFails_AndConcurrentVerifyIsSingleUse()
    {
        var s = await CreateSeededScenarioAsync(otpMaxAttempts: 3, resendCooldownSeconds: 5);
        await using var _ = s.Api;

        using var userClient = s.Api.CreateContextClient(s.UserToken);
        using var driverClient = s.Api.CreateContextClient(s.DriverToken);

        var booking = await CreateAndAcceptBookingAsync(s);

        var arriveResp = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude, s.Pickup.Longitude, 5.0, DateTimeOffset.UtcNow));
        arriveResp.EnsureSuccessStatusCode();

        var firstOtp = (await userClient.GetFromJsonAsync<UserPickupOtpResponseDto>($"/api/v1/bookings/{booking.BookingId}/pickup-otp", JsonOpts))!.OtpCode!;

        // 1. Immediate resend blocked by cooldown (429)
        var earlyResend = await userClient.PostAsync($"/api/v1/bookings/{booking.BookingId}/resend-otp", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, earlyResend.StatusCode);

        // Wait out configured 5s cooldown naturally and resend
        await Task.Delay(5200);
        var resendResp = await userClient.PostAsync($"/api/v1/bookings/{booking.BookingId}/resend-otp", null);
        resendResp.EnsureSuccessStatusCode();
        var secondOtpDto = await resendResp.Content.ReadFromJsonAsync<UserPickupOtpResponseDto>(JsonOpts);
        var secondOtp = secondOtpDto!.OtpCode!;

        // 2. Old OTP must be rejected if different from regenerated OTP
        if (firstOtp != secondOtp)
        {
            var oldVerify = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
                new VerifyPickupOtpRequestDto(firstOtp));
            Assert.Equal(HttpStatusCode.Unauthorized, oldVerify.StatusCode);
        }

        // 3. Exceed max attempts -> OTP gets locked (423) even if correct code is later sent on that locked OTP
        var lockedObserved = false;
        for (var i = 0; i < 4; i++)
        {
            var wrongCode = secondOtp == "000000" ? "111111" : "000000";
            var attempt = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
                new VerifyPickupOtpRequestDto(wrongCode));
            if (attempt.StatusCode == (HttpStatusCode)423)
            {
                lockedObserved = true;
                break;
            }
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }
        Assert.True(lockedObserved);

        var lockedValidAttempt = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(secondOtp));
        Assert.Equal((HttpStatusCode)423, lockedValidAttempt.StatusCode);

        // 4. Test expired OTP rejection (410) after regenerating fresh OTP after cooldown
        await Task.Delay(5200);
        var thirdResend = await userClient.PostAsync($"/api/v1/bookings/{booking.BookingId}/resend-otp", null);
        thirdResend.EnsureSuccessStatusCode();
        var thirdOtpDto = await thirdResend.Content.ReadFromJsonAsync<UserPickupOtpResponseDto>(JsonOpts);
        var thirdOtp = thirdOtpDto!.OtpCode!;

        await s.Api.WithDbAsync(async db =>
        {
            var row = await db.DeliveryOtps.IgnoreQueryFilters().FirstAsync(o => o.Id == thirdOtpDto.OtpId);
            row.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-5);
            await db.SaveChangesAsync();
        });

        var expiredAttempt = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(thirdOtp));
        Assert.Equal(HttpStatusCode.Gone, expiredAttempt.StatusCode);

        // 5. Regenerate fresh active OTP -> fire 8 concurrent verify requests with valid OTP -> exactly ONE succeeds!
        await Task.Delay(5200);
        var fourthResend = await userClient.PostAsync($"/api/v1/bookings/{booking.BookingId}/resend-otp", null);
        fourthResend.EnsureSuccessStatusCode();
        var fourthOtp = (await fourthResend.Content.ReadFromJsonAsync<UserPickupOtpResponseDto>(JsonOpts))!.OtpCode!;

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => driverClient.PostAsJsonAsync(
                $"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
                new VerifyPickupOtpRequestDto(fourthOtp, s.Pickup.Latitude, s.Pickup.Longitude, 4.0, DateTimeOffset.UtcNow)))
            .ToArray();

        var responses = await Task.WhenAll(tasks);
        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, okCount);
        Assert.Equal(7, conflictCount);
    }

    [Fact]
    public async Task EmployeeDeliveryConfirmationMode_HoldsCompletionUntilAuthorizedUserConfirms_AndBlocksForeignFactory()
    {
        var s = await CreateSeededScenarioAsync(requireEmployeeDeliveryConfirmation: true);
        await using var _ = s.Api;

        using var userClient = s.Api.CreateContextClient(s.UserToken);
        using var otherUserClient = s.Api.CreateContextClient(s.SecondUserToken);
        using var driverClient = s.Api.CreateContextClient(s.DriverToken);
        using var foreignUserClient = s.Api.CreateContextClient(s.ForeignUserToken);
        using var foreignDriverClient = s.Api.CreateContextClient(s.ForeignDriverToken);

        var booking = await CreateAndAcceptBookingAsync(s);

        await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(s.Pickup.Latitude, s.Pickup.Longitude, 5.0, DateTimeOffset.UtcNow));

        var otp = (await userClient.GetFromJsonAsync<UserPickupOtpResponseDto>($"/api/v1/bookings/{booking.BookingId}/pickup-otp", JsonOpts))!.OtpCode!;

        // Cross-factory access checks
        Assert.Equal(HttpStatusCode.NotFound, (await foreignUserClient.GetAsync($"/api/v1/bookings/{booking.BookingId}/pickup-otp")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await foreignDriverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp", new VerifyPickupOtpRequestDto(otp))).StatusCode);

        var verify = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(otp, s.Pickup.Latitude, s.Pickup.Longitude, 4.0, DateTimeOffset.UtcNow));
        verify.EnsureSuccessStatusCode();

        // Driver submits delivery -> pauses in ARRIVED_AT_DESTINATION awaiting employee confirmation
        var driverDeliver = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(s.Drop.Latitude, s.Drop.Longitude, 5.0, DateTimeOffset.UtcNow));
        driverDeliver.EnsureSuccessStatusCode();
        var pendingDto = await driverDeliver.Content.ReadFromJsonAsync<DeliveryCompletionResponseDto>(JsonOpts);
        Assert.Equal("ARRIVED_AT_DESTINATION", pendingDto!.Status);
        Assert.True(pendingDto.AwaitingEmployeeConfirmation);

        // Duplicate driver submission must be blocked (409)
        var dupSubmit = await driverClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(s.Drop.Latitude, s.Drop.Longitude, 5.0, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Conflict, dupSubmit.StatusCode);

        // Driver or unauthorized second kiosk user cannot spoof employee delivery confirmation
        Assert.Equal(HttpStatusCode.Forbidden, (await driverClient.PostAsJsonAsync($"/api/v1/bookings/{booking.BookingId}/confirm-delivery", new ConfirmDeliveryRequestDto())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherUserClient.PostAsJsonAsync($"/api/v1/bookings/{booking.BookingId}/confirm-delivery", new ConfirmDeliveryRequestDto())).StatusCode);

        // Authorized booking creator confirms delivery -> COMPLETED & frees MHE + Driver
        var confirm = await userClient.PostAsJsonAsync($"/api/v1/bookings/{booking.BookingId}/confirm-delivery",
            new ConfirmDeliveryRequestDto("Materials received in bay"));
        confirm.EnsureSuccessStatusCode();
        var finalDto = await confirm.Content.ReadFromJsonAsync<DeliveryCompletionResponseDto>(JsonOpts);
        Assert.Equal("COMPLETED", finalDto!.Status);
        Assert.False(finalDto.AwaitingEmployeeConfirmation);
        Assert.Contains("USER_PORTAL", finalDto.ConfirmedByActor);

        await s.Api.WithDbAsync(async db =>
        {
            var drv = await db.DriverAvailabilities.IgnoreQueryFilters().FirstAsync(d => d.DriverId == s.Driver.Id);
            Assert.Equal(DriverAvailabilityStatus.Available, drv.Status);
            Assert.Null(drv.CurrentBookingId);
        });
    }
}
