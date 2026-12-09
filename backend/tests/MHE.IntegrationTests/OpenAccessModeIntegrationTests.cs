using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MHE.API.Controllers;
using MHE.Application.DTOs;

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
}
