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

using Xunit.Abstractions;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase8AdminOperationsAndHardeningTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;
    private readonly ITestOutputHelper _output;

    public Phase8AdminOperationsAndHardeningTests(PostgresTestClusterFixture pg, ITestOutputHelper output)
    {
        _pg = pg;
        _output = output;
    }

    [Fact]
    public async Task AdminRbac_MasterCrud_RoadValidation_AlertsLifecycle_AnalyticsCsv_And_Health()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "0"
            });
        using var superAdmin = api.CreateAdminClient();

        // 1. SUPER_ADMIN creates a new factory via REST API; non-super admin cannot create factories
        var facCode = $"P8FAC_{Guid.NewGuid():N}"[..16];
        var createFacResp = await superAdmin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            facCode, "Plant 8 Heavy Assembly", "UTC", 22.001, 72.001, 2500));
        Assert.Equal(HttpStatusCode.Created, createFacResp.StatusCode);
        var fac = (await createFacResp.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        async Task<string> ProvisionAdminRoleAsync(string role, string station)
        {
            var r = await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
                new ProvisionTokenRequestDto(fac.Id, "FACTORY_ADMIN", null, station, 24, role));
            r.EnsureSuccessStatusCode();
            return (await r.Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        }

        var factoryAdminToken = await ProvisionAdminRoleAsync("FACTORY_ADMIN", "FA-1");
        var operatorToken = await ProvisionAdminRoleAsync("DISPATCH_OPERATOR", "OP-1");
        var fleetMgrToken = await ProvisionAdminRoleAsync("FLEET_MANAGER", "FM-1");
        var auditorToken = await ProvisionAdminRoleAsync("READ_ONLY_AUDITOR", "AUD-1");
        var userToken = (await (await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-P8", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var faClient = api.CreateContextClient(factoryAdminToken);
        using var opClient = api.CreateContextClient(operatorToken);
        using var fmClient = api.CreateContextClient(fleetMgrToken);
        using var audClient = api.CreateContextClient(auditorToken);
        using var usrClient = api.CreateContextClient(userToken);

        // Role Boundaries Checks
        Assert.Equal(HttpStatusCode.Forbidden, (await usrClient.GetAsync("/api/v1/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await faClient.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto("BLK", "Blk", "UTC", 10, 10, 1000))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await audClient.PostAsJsonAsync("/api/v1/admin/mhe/types", new UpsertMheTypeRequestDto("T1", "T1", "D", 100, 1000, 3.0))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await opClient.PostAsJsonAsync("/api/v1/admin/mhe/types", new UpsertMheTypeRequestDto("T2", "T2", "D", 100, 1000, 3.0))).StatusCode);

        // 2. Fleet Manager creates MHE Type, MHE Asset, Driver + Qualification, Locations, and Road Network
        var mheTypeResp = await fmClient.PostAsJsonAsync("/api/v1/admin/mhe/types",
            new UpsertMheTypeRequestDto("FL_5T", "Forklift 5T", "Heavy assembly forklift", 500, 5000, 4.0));
        Assert.Equal(HttpStatusCode.Created, mheTypeResp.StatusCode);
        var mheType = (await mheTypeResp.Content.ReadFromJsonAsync<AdminMheTypeDto>(JsonOpts))!;

        var assetResp = await fmClient.PostAsJsonAsync("/api/v1/admin/mhe/assets",
            new UpsertMheAssetRequestDto(mheType.Id, $"CAT-8-{Guid.NewGuid():N}"[..14], 5000));
        Assert.Equal(HttpStatusCode.Created, assetResp.StatusCode);
        var asset = (await assetResp.Content.ReadFromJsonAsync<AdminMheAssetDto>(JsonOpts))!;

        var drvResp = await fmClient.PostAsJsonAsync("/api/v1/admin/drivers",
            new UpsertDriverRequestDto($"D8_{Guid.NewGuid():N}"[..14], "Operator 8", "B801"));
        Assert.Equal(HttpStatusCode.Created, drvResp.StatusCode);
        var drv = (await drvResp.Content.ReadFromJsonAsync<AdminDriverDto>(JsonOpts))!;

        var qualResp = await fmClient.PostAsJsonAsync($"/api/v1/admin/drivers/{drv.DriverId}/qualifications",
            new AddDriverQualificationRequestDto(mheType.Id, "CERT-8"));
        qualResp.EnsureSuccessStatusCode();

        var drvToken = (await (await faClient.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.DriverId, "TAB-P8", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        using var drvClient = api.CreateContextClient(drvToken);

        await drvClient.PutAsJsonAsync("/api/v1/driver/availability", new UpdateDriverAvailabilityRequestDto("AVAILABLE", 22.0008, 72.0000));

        var pLoc = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/locations",
            new UpsertFactoryLocationRequestDto("BAY_P8", "Pickup Dock 8", "DOCK", "Z1", 22.0010, 72.0000))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;
        var dLoc = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/locations",
            new UpsertFactoryLocationRequestDto("BAY_D8", "Drop Bay 8", "BAY", "Z2", 22.0020, 72.0000))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;

        var n1 = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/road-nodes", new UpsertRoadNodeRequestDto("N1", "Start", "INTERSECTION", 22.0000, 72.0000))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;
        var n2 = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/road-nodes", new UpsertRoadNodeRequestDto("N2", "Pickup", "STATION_ENTRY", 22.0010, 72.0000))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;
        var n3 = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/road-nodes", new UpsertRoadNodeRequestDto("N3", "Drop", "STATION_ENTRY", 22.0020, 72.0000))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;
        var nOrphan = (await (await fmClient.PostAsJsonAsync("/api/v1/admin/road-nodes", new UpsertRoadNodeRequestDto("NORPH", "Orphan", "INTERSECTION", 22.0050, 72.0050))).Content.ReadFromJsonAsync<LiveOperationsRoadNodeDto>(JsonOpts))!;

        await fmClient.PostAsJsonAsync("/api/v1/admin/road-edges", new UpsertRoadEdgeRequestDto(n1.Id, n2.Id, "E12", 4.0));
        await fmClient.PostAsJsonAsync("/api/v1/admin/road-edges", new UpsertRoadEdgeRequestDto(n2.Id, n3.Id, "E23", 4.0));

        // Road validation detects disconnected NORPH cleanly
        var netVal = await audClient.GetFromJsonAsync<RoadNetworkValidationDto>("/api/v1/admin/road-network/validate", JsonOpts);
        Assert.False(netVal!.IsHealthy);
        Assert.Contains("NORPH", netVal.DisconnectedNodeCodes);

        // 3. Connect Admin SignalR TrackingHub -> verify real-time OperationalAlertRaised + booking execution
        var raisedAlerts = new List<OperationalAlertDto>();
        await using var adminHub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress!, "/hubs/tracking"), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(operatorToken);
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            })
            .Build();
        adminHub.On<OperationalAlertDto>("OperationalAlertRaised", a => { lock (raisedAlerts) raisedAlerts.Add(a); });
        await adminHub.StartAsync();

        var createdBooking = (await (await usrClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 2500m, "IMMEDIATE", null, 30, "ST-8",
            new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
            new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude), null))).Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>().ProcessImmediateSweepAsync(createdBooking.BookingId);
        }
        var accept = await drvClient.PostAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/accept", null);
        accept.EnsureSuccessStatusCode();

        // Trying to set an allocated MHE asset to MAINTENANCE must be blocked with 409
        var conflictMaint = await fmClient.PatchAsJsonAsync($"/api/v1/admin/mhe/assets/{asset.Id}/status", new UpdateMheStatusRequestDto("MAINTENANCE"));
        Assert.Equal(HttpStatusCode.Conflict, conflictMaint.StatusCode);

        // Issue report creates deduplicated OperationalAlert & fires SignalR OperationalAlertRaised
        (await usrClient.PostAsJsonAsync($"/api/v1/bookings/{createdBooking.BookingId}/reports", new { category = "DRIVER_LATE", description = "Delayed at security check" })).EnsureSuccessStatusCode();
        (await usrClient.PostAsJsonAsync($"/api/v1/bookings/{createdBooking.BookingId}/reports", new { category = "DRIVER_LATE", description = "Still held at check" })).EnsureSuccessStatusCode();

        await Task.Delay(250);
        lock (raisedAlerts) Assert.NotEmpty(raisedAlerts);

        var openAlerts = await audClient.GetFromJsonAsync<List<OperationalAlertDto>>("/api/v1/admin/alerts?status=OPEN", JsonOpts);
        Assert.Single(openAlerts!);
        Assert.Equal(2, openAlerts![0].OccurrenceCount); // Deduplicated cleanly!

        // ReadOnlyAuditor cannot acknowledge alerts
        Assert.Equal(HttpStatusCode.Forbidden, (await audClient.PostAsJsonAsync($"/api/v1/admin/alerts/{openAlerts[0].Id}/acknowledge", new AlertOperatorActionRequestDto())).StatusCode);

        // DispatchOperator acknowledges, assigns, and resolves alert cleanly
        await opClient.PostAsJsonAsync($"/api/v1/admin/alerts/{openAlerts[0].Id}/acknowledge", new AlertOperatorActionRequestDto("Investigating"));
        await opClient.PostAsJsonAsync($"/api/v1/admin/alerts/{openAlerts[0].Id}/assign", new AlertOperatorActionRequestDto("Assigned", "OP-1"));
        var resolved = await opClient.PostAsJsonAsync($"/api/v1/admin/alerts/{openAlerts[0].Id}/resolve", new AlertOperatorActionRequestDto("Cleared barrier"));
        resolved.EnsureSuccessStatusCode();
        var resolvedDto = await resolved.Content.ReadFromJsonAsync<OperationalAlertDto>(JsonOpts);
        Assert.Equal("RESOLVED", resolvedDto!.Status);

        // Complete full trip -> Verify Dashboard, Analytics Utilization formula, CSV Export, Audit Logs, and Health
        await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(pLoc.Latitude, pLoc.Longitude, 4.0, DateTimeOffset.UtcNow));
        var otp = (await usrClient.GetFromJsonAsync<UserPickupOtpResponseDto>($"/api/v1/bookings/{createdBooking.BookingId}/pickup-otp", JsonOpts))!.OtpCode!;
        await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(otp, pLoc.Latitude, pLoc.Longitude, 4.0, DateTimeOffset.UtcNow));
        await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(dLoc.Latitude, dLoc.Longitude, 4.0, DateTimeOffset.UtcNow));

        var dash = await audClient.GetFromJsonAsync<AdminDashboardSummaryDto>("/api/v1/admin/dashboard", JsonOpts);
        Assert.Equal(1, dash!.CompletedBookings24h);
        Assert.Equal(0, dash.OpenAlertsCount);

        var analytics = await audClient.GetFromJsonAsync<AnalyticsReportDto>("/api/v1/admin/reports/analytics", JsonOpts);
        Assert.Equal(1, analytics!.CompletedBookings);
        Assert.Equal(100.0, analytics.CompletionRatePercent);
        Assert.Contains("Assigned Operating Seconds", analytics.UtilizationFormulaDescription);

        var csvResp = await audClient.GetAsync("/api/v1/admin/reports/export.csv");
        csvResp.EnsureSuccessStatusCode();
        var csv = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("ASSET_UTILIZATION", csv);

        var auditLogs = await audClient.GetFromJsonAsync<List<AuditLogEntryDto>>("/api/v1/admin/audit-logs?action=ADMIN_ROLE_DENIED", JsonOpts);
        Assert.NotEmpty(auditLogs!);

        var healthMetrics = await audClient.GetFromJsonAsync<SystemHealthMetricsDto>("/api/v1/admin/system/health-metrics", JsonOpts);
        Assert.Equal("HEALTHY", healthMetrics!.ServiceStatus);
        Assert.True(healthMetrics.DatabaseConnected);
    }

    [Fact]
    public async Task ConcurrencyLoadBurst_And_BackendRestartRecovery_PreserveOperationalIntegrity()
    {
        var facId = Guid.Empty;
        var bookingIds = new List<Guid>();

        // Server Instance 1: Create multiple drivers/assets, burst 8 bookings concurrently & accept/track
        await using (var api1 = _pg.CreateApiFactory(enableWorkers: false))
        {
            using var admin1 = api1.CreateAdminClient();
            var fac = new Factory { Code = $"RST_{Guid.NewGuid():N}"[..16], Name = "Restart Recovery Plant", CenterLatitude = 23.0, CenterLongitude = 73.0, GeofenceRadiusMeters = 2000 };
            var mheType = new MheType { FactoryId = fac.Id, Code = "FL_3T", Name = "Forklift 3T", MinCapacityKg = 100, MaxCapacityKg = 3000 };
            var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "RP", Name = "Pick", Latitude = 23.001, Longitude = 73.0 };
            var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "RD", Name = "Drop", Latitude = 23.002, Longitude = 73.0 };

            var drivers = Enumerable.Range(0, 6).Select(i => new Driver { DriverCode = $"RD_{i}_{Guid.NewGuid():N}"[..16], DisplayName = $"Drv {i}", BadgeNumber = $"B{i}" }).ToList();
            var assets = Enumerable.Range(0, 6).Select(i => new MheAsset { FactoryId = fac.Id, MheTypeId = mheType.Id, AssetNumber = $"RA-{i}-{Guid.NewGuid():N}"[..14], CapacityKg = 3000 }).ToList();

            await api1.WithDbAsync(async db =>
            {
                db.Factories.Add(fac);
                db.MheTypes.Add(mheType);
                db.FactoryLocations.AddRange(pLoc, dLoc);
                db.MheAssets.AddRange(assets);
                db.Drivers.AddRange(drivers);
                await db.SaveChangesAsync();

                var now = DateTimeOffset.UtcNow;
                foreach (var drv in drivers)
                {
                    db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { FactoryId = fac.Id, DriverId = drv.Id, IsActive = true });
                    db.DriverQualifications.Add(new DriverQualification { FactoryId = fac.Id, DriverId = drv.Id, MheTypeId = mheType.Id, CertificationCode = "RC", ValidFrom = now.AddDays(-1), IsActive = true });
                    db.DriverAvailabilities.Add(new DriverAvailability { FactoryId = fac.Id, DriverId = drv.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = pLoc.Latitude, CurrentLongitude = pLoc.Longitude, LastLocationAt = now, LastHeartbeatAt = now });
                }
                await db.SaveChangesAsync();
            });
            facId = fac.Id;

            // Driver 0 holds an active provisioned context before dispatch sweep runs
            var drv0Token = (await (await admin1.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
                new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drivers[0].Id, "TAB-R0", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
            using var drv0 = api1.CreateContextClient(drv0Token);

            var userToken = (await (await admin1.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
                new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-R", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
            using var usrClient = api1.CreateContextClient(userToken);

            // Burst 6 concurrent booking requests
            var bookingTasks = Enumerable.Range(0, 6).Select(i =>
                usrClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
                    mheType.Id, 1500m, "IMMEDIATE", null, 20, $"LINE-{i}",
                    new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
                    new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude), null)));

            var createdResponses = await Task.WhenAll(bookingTasks);
            Assert.All(createdResponses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

            foreach (var r in createdResponses)
            {
                var dto = await r.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts);
                bookingIds.Add(dto!.BookingId);
            }

            await using (var scope = api1.Services.CreateAsyncScope())
            {
                var eng = scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>();
                await eng.ProcessImmediateSweepAsync(bookingIds[0]);
            }

            // Driver 0 accepts Booking 0 and enters OTP_PENDING before simulated server restart

            var acc = await drv0.PostAsync($"/api/v1/driver/bookings/{bookingIds[0]}/accept", null);
            acc.EnsureSuccessStatusCode();
            var arr = await drv0.PostAsJsonAsync($"/api/v1/driver/bookings/{bookingIds[0]}/arrive-pickup",
                new DriverArrivalRequestDto(pLoc.Latitude, pLoc.Longitude, 4.0, DateTimeOffset.UtcNow));
            arr.EnsureSuccessStatusCode();
        }

        // Server Instance 2 (Fresh process host against identical PostgreSQL 18.6 DB)
        await using (var api2 = _pg.CreateApiFactory(enableWorkers: false))
        {
            using var admin2 = api2.CreateAdminClient();
            var dashAfterRestart = await admin2.GetFromJsonAsync<AdminDashboardSummaryDto>($"/api/v1/admin/dashboard?factoryId={facId}", JsonOpts);
            Assert.NotNull(dashAfterRestart);
            Assert.Equal(6, dashAfterRestart!.ActiveBookings);
            Assert.Equal(6, dashAfterRestart.OperationalMheUnits);
        }
    }

    [Fact]
    public async Task OperationalLatencyProfile_BookingDispatchTrackingDashboard_MeetsIndustrialSlas()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "0"
            });
        using var admin = api.CreateAdminClient();

        var fac = new Factory { Code = $"PERF_{Guid.NewGuid():N}"[..16], Name = "Perf Benchmark Plant", CenterLatitude = 24.0, CenterLongitude = 74.0, GeofenceRadiusMeters = 2000 };
        var mheType = new MheType { FactoryId = fac.Id, Code = "FL_P", Name = "Perf Forklift", MinCapacityKg = 100, MaxCapacityKg = 3000 };
        var pLoc = new FactoryLocation { FactoryId = fac.Id, Code = "PP", Name = "Perf Pick", Latitude = 24.0005, Longitude = 74.0 };
        var dLoc = new FactoryLocation { FactoryId = fac.Id, Code = "PD", Name = "Perf Drop", Latitude = 24.0020, Longitude = 74.0 };
        var n1 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "PN1", Name = "Start", Latitude = 24.0000, Longitude = 74.0 };
        var n2 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "PN2", Name = "Pick", Latitude = 24.0005, Longitude = 74.0 };
        var n3 = new FactoryRoadNode { FactoryId = fac.Id, NodeCode = "PN3", Name = "Drop", Latitude = 24.0020, Longitude = 74.0 };
        var e12 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n1.Id, EndNodeId = n2.Id, EdgeCode = "PE12", DistanceMeters = 55.6, SpeedLimitMps = 4.0, IsOneWay = false };
        var e23 = new FactoryRoadEdge { FactoryId = fac.Id, StartNodeId = n2.Id, EndNodeId = n3.Id, EdgeCode = "PE23", DistanceMeters = 166.8, SpeedLimitMps = 4.0, IsOneWay = false };
        var drv = new Driver { DriverCode = $"PDRV_{Guid.NewGuid():N}"[..16], DisplayName = "Perf Driver", BadgeNumber = "PB1" };
        var asset = new MheAsset { FactoryId = fac.Id, MheTypeId = mheType.Id, AssetNumber = $"PA-{Guid.NewGuid():N}"[..14], CapacityKg = 3000 };

        await api.WithDbAsync(async db =>
        {
            db.Factories.Add(fac);
            db.MheTypes.Add(mheType);
            db.FactoryLocations.AddRange(pLoc, dLoc);
            db.FactoryRoadNodes.AddRange(n1, n2, n3);
            db.FactoryRoadEdges.AddRange(e12, e23);
            db.MheAssets.Add(asset);
            db.Drivers.Add(drv);
            await db.SaveChangesAsync();

            var now = DateTimeOffset.UtcNow;
            db.DriverFactoryAssignments.Add(new DriverFactoryAssignment { FactoryId = fac.Id, DriverId = drv.Id, IsActive = true });
            db.DriverQualifications.Add(new DriverQualification { FactoryId = fac.Id, DriverId = drv.Id, MheTypeId = mheType.Id, CertificationCode = "PCERT", ValidFrom = now.AddDays(-1), IsActive = true });
            db.DriverAvailabilities.Add(new DriverAvailability { FactoryId = fac.Id, DriverId = drv.Id, Status = DriverAvailabilityStatus.Available, IsOnline = true, CurrentLatitude = n1.Latitude, CurrentLongitude = n1.Longitude, LastLocationAt = now, LastHeartbeatAt = now });
            await db.SaveChangesAsync();
        });

        var usrToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "USER_PORTAL", null, "KIOSK-PERF", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvToken = (await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(fac.Id, "DRIVER_PORTAL", drv.Id, "TAB-PERF", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var usr = api.CreateContextClient(usrToken);
        using var drvClient = api.CreateContextClient(drvToken);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var booking = (await (await usr.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 1500m, "IMMEDIATE", null, 20, "PERF-LINE",
            new BookingLocationInputDto(pLoc.Id, pLoc.Name, pLoc.Latitude, pLoc.Longitude),
            new BookingLocationInputDto(dLoc.Id, dLoc.Name, dLoc.Latitude, dLoc.Longitude), null))).Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        var createMs = sw.Elapsed.TotalMilliseconds;

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DynamicDispatchEngine>().ProcessImmediateSweepAsync(booking.BookingId);
        }

        sw.Restart();
        (await drvClient.PostAsync($"/api/v1/driver/bookings/{booking.BookingId}/accept", null)).EnsureSuccessStatusCode();
        var acceptAndRouteMs = sw.Elapsed.TotalMilliseconds;

        var trackingMs = new List<double>();
        for (var i = 0; i < 15; i++)
        {
            var lat = 24.0001 + (i * 0.000025);
            sw.Restart();
            var tr = await drvClient.PostAsJsonAsync("/api/v1/tracking/location",
                new RecordLocationRequestDto(Guid.NewGuid(), booking.BookingId, lat, 74.0, 4.0, 3.8, 0.0, DateTimeOffset.UtcNow.AddSeconds(i)));
            tr.EnsureSuccessStatusCode();
            trackingMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        sw.Restart();
        (await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(pLoc.Latitude, pLoc.Longitude, 4.0, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        var otp = (await usr.GetFromJsonAsync<UserPickupOtpResponseDto>($"/api/v1/bookings/{booking.BookingId}/pickup-otp", JsonOpts))!.OtpCode!;
        (await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{booking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(otp, pLoc.Latitude, pLoc.Longitude, 4.0, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        var otpAndLeg2RouteMs = sw.Elapsed.TotalMilliseconds;

        var dashMs = new List<double>();
        for (var i = 0; i < 10; i++)
        {
            sw.Restart();
            var dash = await admin.GetFromJsonAsync<AdminDashboardSummaryDto>($"/api/v1/admin/dashboard?factoryId={fac.Id}", JsonOpts);
            Assert.NotNull(dash);
            dashMs.Add(sw.Elapsed.TotalMilliseconds);
        }

        var orderedTracking = trackingMs.OrderBy(x => x).ToList();
        var p95TrackingMs = orderedTracking[(int)Math.Floor((orderedTracking.Count - 1) * 0.95)];
        var avgDashMs = dashMs.Average();

        _output.WriteLine($"PERF_SUMMARY: createMs={createMs:F2}, acceptAndRouteMs={acceptAndRouteMs:F2}, p50TrackingMs={orderedTracking[orderedTracking.Count / 2]:F2}, p95TrackingMs={p95TrackingMs:F2}, otpAndLeg2RouteMs={otpAndLeg2RouteMs:F2}, avgDashboardMs={avgDashMs:F2}");

        Assert.True(createMs < 3000, $"CreateBooking took {createMs:F1}ms");
        Assert.True(acceptAndRouteMs < 3000, $"AcceptAndRoute took {acceptAndRouteMs:F1}ms");
        Assert.True(p95TrackingMs < 1500, $"p95 Tracking pipeline API took {p95TrackingMs:F1}ms");
        Assert.True(otpAndLeg2RouteMs < 3000, $"OTP + Leg2 route took {otpAndLeg2RouteMs:F1}ms");
        Assert.True(avgDashMs < 1000, $"Avg Dashboard API took {avgDashMs:F1}ms");
    }
}
