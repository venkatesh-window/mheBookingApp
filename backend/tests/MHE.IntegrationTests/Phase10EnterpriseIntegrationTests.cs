using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MHE.Application.DTOs;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase10EnterpriseIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private const string TestSigningSecret = "caterpillar-phase10-integration-test-secret-minimum-32-chars!!";
    private readonly PostgresTestClusterFixture _pg;

    public Phase10EnterpriseIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string MintOidcJwt(
        string issuer,
        string audience,
        string subject,
        string plantCode,
        string role,
        string? driverCode = null,
        DateTime? expiresUtc = null,
        string? overrideSecret = null)
    {
        var headerJson = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        var exp = new DateTimeOffset(expiresUtc ?? DateTime.UtcNow.AddMinutes(30), TimeSpan.Zero).ToUnixTimeSeconds();
        var nbf = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
        var claims = new Dictionary<string, object>
        {
            ["iss"] = issuer,
            ["aud"] = audience,
            ["nbf"] = nbf,
            ["exp"] = exp,
            ["sub"] = subject,
            ["plant_code"] = plantCode,
            ["roles"] = role,
            ["name"] = $"Oidc User {subject}",
            ["email"] = $"{subject}@cat.internal.test",
            ["department"] = "ASSEMBLY"
        };
        if (!string.IsNullOrWhiteSpace(driverCode))
            claims["driver_code"] = driverCode;

        var headerB64 = Base64Url(Encoding.UTF8.GetBytes(headerJson));
        var payloadB64 = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(claims)));
        var signingInput = $"{headerB64}.{payloadB64}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(overrideSecret ?? TestSigningSecret));
        var sigB64 = Base64Url(hmac.ComputeHash(Encoding.UTF8.GetBytes(signingInput)));
        return $"{signingInput}.{sigB64}";
    }

    [Fact]
    public async Task OidcTokenExchange_RoleAndFactoryIsolation_AndRevocation_WorkAgainstPostgres()
    {
        var issuer = "https://idp.test.local";
        var audience = "cat-mhe-api";

        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["EnterpriseAuth:Enabled"] = "true",
                ["EnterpriseAuth:PreserveNoLoginPortals"] = "true",
                ["EnterpriseAuth:ProviderName"] = "CAT_OIDC_TEST",
                ["EnterpriseAuth:Issuer"] = issuer,
                ["EnterpriseAuth:Audience"] = audience,
                ["EnterpriseAuth:AllowHs256TestKey"] = "true",
                ["EnterpriseAuth:TestSigningSecret"] = TestSigningSecret,
                ["EnterpriseAuth:FactoryCodeMappings:EXT_PLANT_88"] = string.Empty
            });

        using var adminClient = api.CreateAdminClient();
        var code = $"P10A_{Guid.NewGuid():N}"[..16];
        var fResp = await adminClient.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            code, "Phase 10 Auth Factory", "UTC", 28.5000, 77.2000, 1500));
        Assert.Equal(HttpStatusCode.Created, fResp.StatusCode);
        var factory = (await fResp.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        var secondCode = $"P10B_{Guid.NewGuid():N}"[..16];
        var f2Resp = await adminClient.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            secondCode, "Second Factory", "UTC", 28.6000, 77.3000, 1500));
        var factory2 = (await f2Resp.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        // 1. Public enterprise auth status endpoint
        using var anon = api.CreateClient();
        var status = await anon.GetFromJsonAsync<EnterpriseAuthStatusDto>("/api/v1/auth/enterprise/status");
        Assert.True(status!.OidcEnabled);
        Assert.True(status.PreserveNoLoginPortals);

        // 2. Tampered signature -> 401
        var badSigJwt = MintOidcJwt(issuer, audience, "user-bad", code, "CAT_DISPATCH_OPERATOR", overrideSecret: "wrong-signing-key-value-32-chars-minimum-1234");
        var badResp = await anon.PostAsJsonAsync("/api/v1/auth/enterprise/exchange", new EnterpriseTokenExchangeRequestDto(badSigJwt, "OPS-BAD"));
        Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);

        // 3. Expired token -> 401
        var expiredJwt = MintOidcJwt(issuer, audience, "user-exp", code, "CAT_DISPATCH_OPERATOR", expiresUtc: DateTime.UtcNow.AddMinutes(-10));
        var expResp = await anon.PostAsJsonAsync("/api/v1/auth/enterprise/exchange", new EnterpriseTokenExchangeRequestDto(expiredJwt, "OPS-EXP"));
        Assert.Equal(HttpStatusCode.Unauthorized, expResp.StatusCode);

        // 4. Unmapped role -> 403
        var unmappedRoleJwt = MintOidcJwt(issuer, audience, "user-unknown", code, "EXTERNAL_UNKNOWN_ROLE");
        var roleResp = await anon.PostAsJsonAsync("/api/v1/auth/enterprise/exchange", new EnterpriseTokenExchangeRequestDto(unmappedRoleJwt, "OPS-U"));
        Assert.Equal(HttpStatusCode.Forbidden, roleResp.StatusCode);

        // 5. Valid DISPATCH_OPERATOR token -> exchange & direct Bearer use + cross-factory rejection
        var validOpJwt = MintOidcJwt(issuer, audience, "oidc-op-42", code, "CAT_DISPATCH_OPERATOR");
        var exchResp = await anon.PostAsJsonAsync("/api/v1/auth/enterprise/exchange", new EnterpriseTokenExchangeRequestDto(validOpJwt, "DESK-42"));
        Assert.Equal(HttpStatusCode.OK, exchResp.StatusCode);
        var exchanged = (await exchResp.Content.ReadFromJsonAsync<EnterpriseTokenExchangeResponseDto>(JsonOpts))!;
        Assert.Equal(factory.Id, exchanged.Identity.FactoryId);
        Assert.Equal("DISPATCH_OPERATOR", exchanged.Identity.AdminRole);

        // Direct OIDC Bearer auth on Admin endpoint succeeds cleanly for authorized factory
        using var directOidcClient = api.CreateClient();
        directOidcClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", validOpJwt);
        var okDashboard = await directOidcClient.GetAsync($"/api/v1/admin/dashboard?factoryId={factory.Id}");
        Assert.Equal(HttpStatusCode.OK, okDashboard.StatusCode);

        // Cross-factory attempt using another factoryId is blocked 403!
        var crossFactory = await directOidcClient.GetAsync($"/api/v1/admin/dashboard?factoryId={factory2.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, crossFactory.StatusCode);

        // Role escalation check: DISPATCH_OPERATOR cannot call SuperAdmin factory creation -> 403
        var forbiddenCreate = await directOidcClient.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            "ATTEMPT_ESC", "Should Fail", "UTC", 28.5, 77.2, 500));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCreate.StatusCode);

        // Non-admin employee OIDC token rejected 403 on admin endpoints, succeeds on user factory context!
        var empJwt = MintOidcJwt(issuer, audience, "emp-100", code, "CAT_EMPLOYEE");
        using var empClient = api.CreateClient();
        empClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", empJwt);
        Assert.Equal(HttpStatusCode.Forbidden, (await empClient.GetAsync("/api/v1/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await empClient.GetAsync("/api/v1/factory/context")).StatusCode);

        // Logout revokes exchanged provisioned context token immediately
        using var sessionClient = api.CreateClient();
        sessionClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", exchanged.ContextToken);
        Assert.Equal(HttpStatusCode.OK, (await sessionClient.GetAsync("/api/v1/admin/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sessionClient.PostAsJsonAsync("/api/v1/auth/enterprise/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sessionClient.GetAsync("/api/v1/admin/dashboard")).StatusCode);
    }

    [Fact]
    public async Task SandboxIntegrations_MaintenanceBlockPreventsDispatch_And_NotificationsDeadLetterAndRetryWork()
    {
        await using var api = _pg.CreateApiFactory(
            enableWorkers: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["EnterpriseIntegrations:EmployeeDirectory:Mode"] = "SandboxMock",
                ["EnterpriseIntegrations:DriverRoster:Mode"] = "SandboxMock",
                ["EnterpriseIntegrations:MheInventory:Mode"] = "SandboxMock",
                ["EnterpriseIntegrations:Maintenance:Mode"] = "SandboxMock",
                ["EnterpriseIntegrations:Notifications:Mode"] = "SandboxMock"
            });

        using var admin = api.CreateAdminClient();
        var facCode = $"P10S_{Guid.NewGuid():N}"[..16];
        var fResp = await admin.PostAsJsonAsync("/api/v1/admin/factories", new CreateFactoryRequestDto(
            facCode, "Phase 10 Sync Plant", "UTC", 28.501, 77.201, 2000));
        var factory = (await fResp.Content.ReadFromJsonAsync<AdminFactoryDto>(JsonOpts))!;

        // Create baseline MHE Type + Pickup/Drop locations + Road Network
        var mheTypeResp = await admin.PostAsJsonAsync($"/api/v1/admin/mhe/types?factoryId={factory.Id}",
            new UpsertMheTypeRequestDto("FORKLIFT_5T", "Forklift 5T", "5T", 500, 5000, 2.8));
        var mheType = (await mheTypeResp.Content.ReadFromJsonAsync<AdminMheTypeDto>(JsonOpts))!;

        var loc1 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/locations?factoryId={factory.Id}",
            new UpsertFactoryLocationRequestDto("BAY_A", "Bay A", "BAY", "Z1", 28.5010, 77.2010, true, true))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;
        var loc2 = (await (await admin.PostAsJsonAsync($"/api/v1/admin/locations?factoryId={factory.Id}",
            new UpsertFactoryLocationRequestDto("DOCK_B", "Dock B", "DOCK", "Z2", 28.5025, 77.2025, true, true))).Content.ReadFromJsonAsync<FactoryLocationDto>(JsonOpts))!;

        // 1. Trigger Employee Directory, Driver Roster & MHE Inventory Sandbox Sync
        var empSync = await (await admin.PostAsJsonAsync(
            $"/api/v1/admin/integrations/EMPLOYEE_DIRECTORY/sync?factoryId={factory.Id}",
            new TriggerIntegrationSyncRequestDto("FULL", "sync-emp-once"))).Content.ReadFromJsonAsync<IntegrationSyncRunDto>(JsonOpts);
        Assert.Equal("SUCCEEDED", empSync!.Status);
        Assert.Equal(2, empSync.RecordsApplied);

        // Repeat with same idempotency key -> idempotent replay
        var empReplay = await (await admin.PostAsJsonAsync(
            $"/api/v1/admin/integrations/EMPLOYEE_DIRECTORY/sync?factoryId={factory.Id}",
            new TriggerIntegrationSyncRequestDto("FULL", "sync-emp-once"))).Content.ReadFromJsonAsync<IntegrationSyncRunDto>(JsonOpts);
        Assert.Equal(empSync.Id, empReplay!.Id);

        var drvSync = await (await admin.PostAsJsonAsync(
            $"/api/v1/admin/integrations/DRIVER_ROSTER/sync?factoryId={factory.Id}",
            new TriggerIntegrationSyncRequestDto("FULL", null))).Content.ReadFromJsonAsync<IntegrationSyncRunDto>(JsonOpts);
        Assert.Equal("SUCCEEDED", drvSync!.Status);
        Assert.Equal(1, drvSync.RecordsApplied);

        var mheSync = await (await admin.PostAsJsonAsync(
            $"/api/v1/admin/integrations/MHE_INVENTORY/sync?factoryId={factory.Id}",
            new TriggerIntegrationSyncRequestDto("FULL", null))).Content.ReadFromJsonAsync<IntegrationSyncRunDto>(JsonOpts);
        Assert.Equal("SUCCEEDED", mheSync!.Status);
        Assert.Equal(1, mheSync.RecordsApplied);

        // 2. Provision kiosk user token (no-login preserved!) & create booking -> triggers BOOKING_CREATED notification log!
        var provUser = await (await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new { factoryId = factory.Id, contextType = "USER_PORTAL", deviceOrStationCode = "KIOSK-P10" }))
            .Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts);

        using var userClient = api.CreateClient();
        userClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", provUser!.Token);

        var bResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id,
            1500m,
            "IMMEDIATE",
            null,
            30,
            "KIOSK-P10",
            new BookingLocationInputDto(loc1.Id, "Bay A", loc1.Latitude, loc1.Longitude),
            new BookingLocationInputDto(loc2.Id, "Dock B", loc2.Latitude, loc2.Longitude),
            "Enterprise integration notification check"));
        Assert.Equal(HttpStatusCode.Created, bResp.StatusCode);

        var notifLogs = await admin.GetFromJsonAsync<List<NotificationDeliveryLogDto>>(
            $"/api/v1/admin/integrations/notifications?factoryId={factory.Id}", JsonOpts);
        Assert.NotNull(notifLogs);
        Assert.Contains(notifLogs!, n => n.TemplateKey == "BOOKING_CREATED" && n.Status == "SENT");

        // 3. Apply Maintenance Block directly via IEnterpriseSyncApplier (simulating external CMMS work order) -> blocks MHE & prevents new immediate booking capacity!
        using (var scope = api.Services.CreateScope())
        {
            var applier = scope.ServiceProvider.GetRequiredService<IEnterpriseSyncApplier>();
            var maintRes = await applier.ApplyMaintenanceEventsAsync(factory.Id, new[]
            {
                new ExternalMaintenanceEventRecord(
                    "WO-9901",
                    facCode,
                    "MHE-SB-01",
                    AlertSeverity.Critical,
                    BlocksDispatch: true,
                    IsCleared: false,
                    TargetStatus: MheOperationalStatus.Maintenance,
                    Reason: "Hydraulic brake sensor fault",
                    ReportedAtUtc: DateTimeOffset.UtcNow)
            });
            Assert.Equal(1, maintRes.Applied);
        }

        // Verify booking creation now fails 409 NO_OPERATIONAL_MHE because synced asset was blocked by Maintenance!
        var blockedBookingResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 1500m, "IMMEDIATE", null, 30, "KIOSK-P10",
            new BookingLocationInputDto(loc1.Id, "Bay A", loc1.Latitude, loc1.Longitude),
            new BookingLocationInputDto(loc2.Id, "Dock B", loc2.Latitude, loc2.Longitude),
            "Should be blocked during maintenance"));
        Assert.Equal(HttpStatusCode.Conflict, blockedBookingResp.StatusCode);

        // 4. Verify Maintenance Clearance restores operational readiness
        using (var scope = api.Services.CreateScope())
        {
            var applier = scope.ServiceProvider.GetRequiredService<IEnterpriseSyncApplier>();
            var clearRes = await applier.ApplyMaintenanceEventsAsync(factory.Id, new[]
            {
                new ExternalMaintenanceEventRecord(
                    "WO-9901",
                    facCode,
                    "MHE-SB-01",
                    AlertSeverity.Info,
                    BlocksDispatch: false,
                    IsCleared: true,
                    TargetStatus: MheOperationalStatus.Operational,
                    Reason: "Repaired and inspected",
                    ReportedAtUtc: DateTimeOffset.UtcNow)
            });
            Assert.Equal(1, clearRes.Applied);
        }

        var restoredBookingResp = await userClient.PostAsJsonAsync("/api/v1/bookings", new CreateBookingRequestDto(
            mheType.Id, 1500m, "IMMEDIATE", null, 30, "KIOSK-P10",
            new BookingLocationInputDto(loc1.Id, "Bay A", loc1.Latitude, loc1.Longitude),
            new BookingLocationInputDto(loc2.Id, "Dock B", loc2.Latitude, loc2.Longitude),
            "Operational again"));
        Assert.Equal(HttpStatusCode.Created, restoredBookingResp.StatusCode);

        // 5. Dead-letter queue persistence & manual admin replay verification
        Guid deadLetterId;
        using (var scope = api.Services.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IEnterpriseIntegrationRepository>();
            var dl = new IntegrationDeadLetter
            {
                FactoryId = factory.Id,
                Domain = IntegrationDomain.DriverRoster,
                OperationName = "SYNC_DRIVER_ROSTER",
                IdempotencyKey = "dl-test-1",
                CorrelationId = "corr-dl-1",
                PayloadJson = "{}",
                ErrorCode = "TIMEOUT",
                ErrorMessage = "Simulated upstream timeout",
                AttemptCount = 1,
                MaxRetries = 3,
                Status = DeadLetterStatus.PendingRetry,
                LastAttemptAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow
            };
            await repo.AddDeadLetterAsync(dl);
            await repo.SaveChangesAsync();
            deadLetterId = dl.Id;
        }

        var deadLetters = await admin.GetFromJsonAsync<List<IntegrationDeadLetterDto>>(
            $"/api/v1/admin/integrations/dead-letters?factoryId={factory.Id}", JsonOpts);
        Assert.Contains(deadLetters!, d => d.Id == deadLetterId && d.Status == "PENDING_RETRY");

        var retryResp = await admin.PostAsJsonAsync(
            $"/api/v1/admin/integrations/dead-letters/{deadLetterId}/retry?factoryId={factory.Id}",
            new { });
        retryResp.EnsureSuccessStatusCode();
        var retried = await retryResp.Content.ReadFromJsonAsync<IntegrationDeadLetterDto>(JsonOpts);
        Assert.Equal("RETRIED_SUCCEEDED", retried!.Status);
    }
}
