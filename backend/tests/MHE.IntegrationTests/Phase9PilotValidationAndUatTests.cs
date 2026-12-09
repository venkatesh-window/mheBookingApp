using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using MHE.Application.DTOs;
using MHE.Application.Modules.Dispatch;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase9PilotValidationAndUatTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase9PilotValidationAndUatTests(PostgresTestClusterFixture pg) => _pg = pg;

    private static string ResolveTemplatesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "shared", "pilot-templates");
            if (Directory.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate shared/pilot-templates directory.");
    }

    private static async Task PostCsvImportAsync(HttpClient client, string datasetType, string filePath, Guid factoryId)
    {
        using var form = new MultipartFormDataContent();
        var bytes = await File.ReadAllBytesAsync(filePath);
        form.Add(new ByteArrayContent(bytes), "file", Path.GetFileName(filePath));
        var resp = await client.PostAsync($"/api/v1/admin/import/{datasetType}?format=csv&dryRun=false&factoryId={factoryId}", form);
        resp.EnsureSuccessStatusCode();
        var res = await resp.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts);
        Assert.Equal("SUCCEEDED", res!.Status);
        Assert.Equal(0, res.RejectedRows);
    }

    [Fact]
    public async Task PilotDatasetImport_Full29StepEndToEnd_UatWorkflow_And_FeedbackLifecycle()
    {
        var templatesDir = ResolveTemplatesDir();
        await using var api = _pg.CreateApiFactory(
            enableWorkers: true,
            extraConfig: new Dictionary<string, string?>
            {
                ["Tracking:MinBroadcastIntervalSeconds"] = "0"
            });

        using var superAdmin = api.CreateAdminClient();

        // Step 0: Create distinct Pilot factory (IsPilot = true) with 2s expansion interval for real worker test speed
        var pilotCode = $"PLT_{Guid.NewGuid():N}"[..16];
        var createFacResp = await superAdmin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            pilotCode,
            "PILOT SYNTHETIC UAT PLANT",
            "UTC",
            28.5010,
            77.2010,
            2000,
            IsPilot: true));
        Assert.Equal(HttpStatusCode.Created, createFacResp.StatusCode);
        var pilotFac = (await createFacResp.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;
        Assert.True(pilotFac.IsPilot);

        // Configure fast 2s expansion for UAT timing + requireEmployeeDeliveryConfirmation = false
        await superAdmin.PutAsJsonAsync($"/api/v1/admin/factories/{pilotFac.Id}/dispatch-config",
            pilotFac.DispatchConfig with { InitialRadiusMeters = 100, RadiusIncrementMeters = 100, ExpansionIntervalSeconds = 2, MaxRadiusMeters = 800 });

        // Replace PILOT_PLANT_UAT code in CSVs dynamically so each parallel/repeat test factory is uniquely scoped
        string RewriteCsv(string fileName) =>
            File.ReadAllText(Path.Combine(templatesDir, fileName)).Replace("PILOT_PLANT_UAT", pilotFac.Code);

        async Task ImportTextCsvAsync(string datasetType, string content)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(content)), "file", $"{datasetType}.csv");
            var r = await superAdmin.PostAsync($"/api/v1/admin/import/{datasetType}?format=csv&dryRun=false&factoryId={pilotFac.Id}", form);
            r.EnsureSuccessStatusCode();
            var dto = await r.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts);
            Assert.Equal("SUCCEEDED", dto!.Status);
            Assert.Equal(0, dto.RejectedRows);
        }

        await ImportTextCsvAsync("factory-locations", RewriteCsv("PILOT_UAT_SYNTHETIC_locations.csv"));
        await ImportTextCsvAsync("factory-road-nodes", RewriteCsv("PILOT_UAT_SYNTHETIC_road_nodes.csv"));
        await ImportTextCsvAsync("factory-road-edges", RewriteCsv("PILOT_UAT_SYNTHETIC_road_edges.csv"));
        await ImportTextCsvAsync("mhe-types", RewriteCsv("PILOT_UAT_SYNTHETIC_mhe_types.csv"));
        await ImportTextCsvAsync("mhe-assets", RewriteCsv("PILOT_UAT_SYNTHETIC_mhe_assets.csv"));
        await ImportTextCsvAsync("drivers", RewriteCsv("PILOT_UAT_SYNTHETIC_drivers.csv"));
        await ImportTextCsvAsync("driver-factory-assignments", RewriteCsv("PILOT_UAT_SYNTHETIC_driver_factory_assignments.csv"));
        await ImportTextCsvAsync("driver-qualifications", RewriteCsv("PILOT_UAT_SYNTHETIC_driver_qualifications.csv"));

        // 9.2 Formal Dataset Validation Report API verifies PILOT factory is ready for operations
        var auditorToken = (await (await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(pilotFac.Id, "FACTORY_ADMIN", null, "PILOT-AUD", 24, "READ_ONLY_AUDITOR"))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        using var audClient = api.CreateContextClient(auditorToken);

        var dsReport = await audClient.GetFromJsonAsync<FactoryDatasetValidationReportDto>("/api/v1/admin/validation/dataset-report", JsonOpts);
        Assert.NotNull(dsReport);
        Assert.True(dsReport!.IsReadyForOperations, string.Join(" | ", dsReport.Findings.Select(f => $"{f.Code}:{f.Message}")));
        Assert.Equal(0, dsReport.ErrorsCount);
        Assert.Equal(1, dsReport.ConnectedComponentCount);
        Assert.True(dsReport.IsPilot);

        // Provision User Portal and Driver 1 tokens (Driver 1 is stationed at PN_GATE ~111m from PILOT_BAY_B1 or ~167m from Dock A depending on coords)
        var drivers = await audClient.GetFromJsonAsync<List<AdminDriverDto>>("/api/v1/admin/drivers", JsonOpts);
        var drv1 = drivers!.First(d => d.DriverCode == "PLT_DRV_01");

        var userToken = (await (await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(pilotFac.Id, "USER_PORTAL", null, "PILOT-KIOSK-01", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var drvToken = (await (await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(pilotFac.Id, "DRIVER_PORTAL", drv1.DriverId, "PILOT-TAB-01", 24))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;
        var adminOpToken = (await (await superAdmin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(pilotFac.Id, "FACTORY_ADMIN", null, "PILOT-OP-01", 24, "DISPATCH_OPERATOR"))).Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts))!.Token;

        using var usrClient = api.CreateContextClient(userToken);
        using var drvClient = api.CreateContextClient(drvToken);
        using var opClient = api.CreateContextClient(adminOpToken);

        // Connect Driver SignalR + User SignalR
        var driverOffers = new List<IncomingBookingRequestDto>();
        await using var driverHub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress!, "/hubs/driver"), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(drvToken);
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            })
            .Build();
        driverHub.On<IncomingBookingRequestDto>("NewBookingRequest", o => { lock (driverOffers) driverOffers.Add(o); });
        await driverHub.StartAsync();

        var userOtps = new List<PickupOtpGeneratedEventDto>();
        var completedEvents = new List<DeliveryCompletedEventDto>();
        var locationUpdates = new List<DriverLocationUpdatedDto>();
        await using var userHub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress!, "/hubs/booking"), opts =>
            {
                opts.AccessTokenProvider = () => Task.FromResult<string?>(userToken);
                opts.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            })
            .Build();
        userHub.On<PickupOtpGeneratedEventDto>("OtpGeneratedForUser", o => { lock (userOtps) userOtps.Add(o); });
        userHub.On<DeliveryCompletedEventDto>("DeliveryCompleted", d => { lock (completedEvents) completedEvents.Add(d); });
        userHub.On<DriverLocationUpdatedDto>("DriverLocationUpdated", l => { lock (locationUpdates) locationUpdates.Add(l); });
        await userHub.StartAsync();

        // Driver starts at PN_GATE (28.5000, 77.2000) -> ~167m from PILOT_BAY_B1 (28.5015, 77.2015) so 100m misses & 200m matches!
        //Wait: distance from (28.5000, 77.2000) to (28.5015, 77.2015): dy=166.8m, dx=146.6m -> ~222m!
        // Place driver at PN_DOCK_A (28.5005, 77.2000) -> distance to PILOT_BAY_B1 (28.5015, 77.2015) is sqrt(111.2^2 + 146.6^2) = ~184m (strictly inside 200m expansion!)
        (await drvClient.PutAsJsonAsync("/api/v1/driver/availability", new UpdateDriverAvailabilityRequestDto("AVAILABLE", 28.5005, 77.2000))).EnsureSuccessStatusCode();

        // 1-5: User loads locations, MHE types, selects PICKUP=PILOT_BAY_B1, DROP=PILOT_STAGING_C, MHE=PILOT_FL_3T, submits booking
        var locs = await usrClient.GetFromJsonAsync<List<FactoryLocationDto>>("/api/v1/factory/locations", JsonOpts);
        var pickupLoc = locs!.First(l => l.Code == "PILOT_BAY_B1");
        var dropLoc = locs!.First(l => l.Code == "PILOT_STAGING_C");
        var types = await usrClient.GetFromJsonAsync<List<MheTypeSummaryDto>>("/api/v1/mhe/types", JsonOpts);
        var flType = types!.First(t => t.Code == "PILOT_FL_3T");

        var createBookResp = await usrClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            flType.Id, 2000m, "IMMEDIATE", null, 30, "PILOT-KIOSK-01",
            new BookingLocationInputDto(pickupLoc.Id, pickupLoc.Name, pickupLoc.Latitude, pickupLoc.Longitude),
            new BookingLocationInputDto(dropLoc.Id, dropLoc.Name, dropLoc.Latitude, dropLoc.Longitude),
            "Phase 9 E2E Pilot UAT"));
        Assert.Equal(HttpStatusCode.Created, createBookResp.StatusCode);
        var createdBooking = (await createBookResp.Content.ReadFromJsonAsync<BookingResponseDto>(JsonOpts))!;
        await userHub.InvokeAsync("SubscribeBooking", createdBooking.BookingId);

        // 7-9: Wait up to 6s for live DynamicDispatchWorker to expand radius 100m -> 200m and push NewBookingRequest to DriverHub
        IncomingBookingRequestDto? receivedOffer = null;
        for (var i = 0; i < 30; i++)
        {
            lock (driverOffers)
                receivedOffer = driverOffers.FirstOrDefault(o => o.BookingId == createdBooking.BookingId);
            if (receivedOffer is not null) break;
            await Task.Delay(200);
        }
        Assert.NotNull(receivedOffer);
        Assert.Equal(200, receivedOffer!.NotifiedAtRadiusMeters);

        // 10-12: Driver atomically accepts booking -> MHE allocated & A* LEG_TO_PICKUP route returned
        var acceptResp = await drvClient.PostAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/accept", null);
        acceptResp.EnsureSuccessStatusCode();
        var accepted = (await acceptResp.Content.ReadFromJsonAsync<AcceptBookingResponseDto>(JsonOpts))!;
        Assert.Equal("ACCEPTED", accepted.Status);
        Assert.NotNull(accepted.RouteToPickup);
        Assert.True(accepted.RouteToPickup!.IsAvailable);

        // 13-17: Driver starts pickup navigation, streams noisy GPS points (Kalman + HMM/Viterbi), User receives live tracking updates
        (await drvClient.PostAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/start-pickup-route", null)).EnsureSuccessStatusCode();
        var gpsWaypoints = new (double Lat, double Lon)[]
        {
            (28.5008, 77.2001),
            (28.5012, 77.1999),
            (28.5015, 77.2007),
            (28.5015, 77.2013)
        };
        foreach (var (wp, idx) in gpsWaypoints.Select((p, i) => (p, i)))
        {
            var gResp = await drvClient.PostAsJsonAsync("/api/v1/tracking/location",
                new RecordLocationRequestDto(Guid.NewGuid(), createdBooking.BookingId, wp.Lat, wp.Lon, 6.0, 3.5, 45.0, DateTimeOffset.UtcNow.AddSeconds(idx)));
            gResp.EnsureSuccessStatusCode();
        }
        await Task.Delay(200);
        lock (locationUpdates) Assert.NotEmpty(locationUpdates);
        var snap = await usrClient.GetFromJsonAsync<TrackingSnapshotDto>($"/api/v1/tracking/bookings/{createdBooking.BookingId}/latest", JsonOpts);
        Assert.NotNull(snap!.MapMatchConfidence);

        // 18-23: Driver arrives at pickup -> User receives OTP via BookingHub -> Driver verifies OTP -> LEG_TO_DESTINATION A* route active
        (await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/arrive-pickup",
            new DriverArrivalRequestDto(pickupLoc.Latitude, pickupLoc.Longitude, 4.0, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();

        PickupOtpGeneratedEventDto? userOtpEvent = null;
        for (var i = 0; i < 15; i++)
        {
            lock (userOtps) userOtpEvent = userOtps.LastOrDefault();
            if (userOtpEvent is not null) break;
            await Task.Delay(100);
        }
        Assert.NotNull(userOtpEvent);
        Assert.Equal(6, userOtpEvent!.OtpCode.Length);

        var verifyResp = await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/verify-otp",
            new VerifyPickupOtpRequestDto(userOtpEvent.OtpCode, pickupLoc.Latitude, pickupLoc.Longitude, 4.0, DateTimeOffset.UtcNow));
        verifyResp.EnsureSuccessStatusCode();
        var verified = (await verifyResp.Content.ReadFromJsonAsync<VerifyPickupOtpResponseDto>(JsonOpts))!;
        Assert.Equal("EN_ROUTE_TO_DESTINATION", verified.Status);
        Assert.NotNull(verified.DestinationRoute);
        Assert.Equal("LEG_TO_DESTINATION", verified.DestinationRoute!.LegType);
        Assert.True(verified.DestinationRoute.IsAvailable);

        // 24-27: Driver reaches drop bay & completes delivery -> User receives DeliveryCompleted SignalR push
        (await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/arrive-destination",
            new DriverArrivalRequestDto(dropLoc.Latitude, dropLoc.Longitude, 4.0, DateTimeOffset.UtcNow))).EnsureSuccessStatusCode();
        var deliverResp = await drvClient.PostAsJsonAsync($"/api/v1/driver/bookings/{createdBooking.BookingId}/deliver",
            new CompleteDeliveryRequestDto(dropLoc.Latitude, dropLoc.Longitude, 4.0, DateTimeOffset.UtcNow, null, "Staged inside Zone-South"));
        deliverResp.EnsureSuccessStatusCode();

        await Task.Delay(200);
        lock (completedEvents) Assert.NotEmpty(completedEvents);

        // 28-29: Admin dashboard, audit logs, and User/Driver Pilot Feedback submission + triage workflow
        var dash = await opClient.GetFromJsonAsync<AdminDashboardSummaryDto>("/api/v1/admin/dashboard", JsonOpts);
        Assert.Equal(1, dash!.CompletedBookings24h);

        var auditRows = await audClient.GetFromJsonAsync<List<AuditLogEntryDto>>("/api/v1/admin/audit-logs?pageSize=100", JsonOpts);
        Assert.Contains(auditRows!, a => a.Action == "BOOKING_DELIVERY_COMPLETED");

        // Submit Employee & Driver Pilot Feedback (Critical raises OperationalAlert; Reviewer cannot be ReadOnlyAuditor)
        var fbResp = await usrClient.PostAsJsonAsync("/api/v1/feedback", new CreatePilotFeedbackRequestDto(
            "GPS_ACCURACY", "CRITICAL", "Indoor corner signal drop near Crane Hazard", "Observed high HDOP near steel truss.", createdBooking.BookingReference));
        Assert.Equal(HttpStatusCode.Created, fbResp.StatusCode);
        var fbItem = (await fbResp.Content.ReadFromJsonAsync<PilotFeedbackDto>(JsonOpts))!;

        var fbDrvResp = await drvClient.PostAsJsonAsync("/api/v1/feedback", new CreatePilotFeedbackRequestDto(
            "DRIVER_USABILITY", "INFO", "Clear turn arrows at Junction J1", "Tablet keypad responsive with gloves.", createdBooking.BookingReference));
        Assert.Equal(HttpStatusCode.Created, fbDrvResp.StatusCode);

        // Auditor read succeeds, mutation returns 403
        var fbList = await audClient.GetFromJsonAsync<List<PilotFeedbackDto>>("/api/v1/admin/pilot/feedback", JsonOpts);
        Assert.Equal(2, fbList!.Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await audClient.PatchAsJsonAsync($"/api/v1/admin/pilot/feedback/{fbItem.Id}",
            new ReviewPilotFeedbackRequestDto("RESOLVED", "Forbidden"))).StatusCode);

        // Critical feedback created an Open Alert, Dispatch Operator resolves feedback cleanly
        var openAlerts = await opClient.GetFromJsonAsync<List<OperationalAlertDto>>("/api/v1/admin/alerts?status=OPEN", JsonOpts);
        Assert.Contains(openAlerts!, a => a.DeduplicationKey.StartsWith("PILOTFB:", StringComparison.Ordinal));

        var resolvedFbResp = await opClient.PatchAsJsonAsync($"/api/v1/admin/pilot/feedback/{fbItem.Id}",
            new ReviewPilotFeedbackRequestDto("RESOLVED", "Added beacon placement evaluation note to pilot tracker"));
        resolvedFbResp.EnsureSuccessStatusCode();
        var resolvedFb = await resolvedFbResp.Content.ReadFromJsonAsync<PilotFeedbackDto>(JsonOpts);
        Assert.Equal("RESOLVED", resolvedFb!.Status);
    }
}
