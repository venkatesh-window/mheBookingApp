using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MHE.Application.DTOs;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.IntegrationTests;

[Collection("PostgresCluster")]
public sealed class Phase2FoundationIntegrationTests
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly PostgresTestClusterFixture _pg;

    public Phase2FoundationIntegrationTests(PostgresTestClusterFixture pg) => _pg = pg;

    [Fact]
    public async Task HealthAndSwaggerEndpoints_RespondHealthy()
    {
        await using var api = _pg.CreateApiFactory();
        using var client = api.CreateClient();

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");
        var swagger = await client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, swagger.StatusCode);
    }

    [Fact]
    public async Task DatabaseConstraints_CrossFactoryBookingLocationLink_FailsAtPostgreSqlLevel()
    {
        await using var api = _pg.CreateApiFactory();
        await api.WithDbAsync(async db =>
        {
            var facA = new Factory { Code = $"FA_{Guid.NewGuid():N}"[..16], Name = "Factory A", CenterLatitude = 0, CenterLongitude = 0, GeofenceRadiusMeters = 1000 };
            var facB = new Factory { Code = $"FB_{Guid.NewGuid():N}"[..16], Name = "Factory B", CenterLatitude = 1, CenterLongitude = 1, GeofenceRadiusMeters = 1000 };
            db.Factories.AddRange(facA, facB);

            var locB = new FactoryLocation { FactoryId = facB.Id, Code = "LOC_B", Name = "B Loc", Latitude = 1, Longitude = 1 };
            var mheTypeA = new MheType { FactoryId = facA.Id, Code = "FL_A", Name = "Forklift A", MinCapacityKg = 1000, MaxCapacityKg = 3000 };
            db.FactoryLocations.Add(locB);
            db.MheTypes.Add(mheTypeA);
            await db.SaveChangesAsync();

            var bookingA = new Booking
            {
                BookingReference = $"REF-{Guid.NewGuid():N}"[..16],
                FactoryId = facA.Id,
                MheTypeId = mheTypeA.Id,
                RequestedStationLabel = "ST1"
            };
            bookingA.Locations.Add(new BookingLocation
            {
                BookingId = bookingA.Id,
                FactoryId = facA.Id,
                Role = BookingLocationRole.Pickup,
                FactoryLocationId = locB.Id, // Cross-factory reference!
                Label = "Cross-factory hijack",
                Latitude = 0,
                Longitude = 0
            });
            db.Bookings.Add(bookingA);

            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
    }

    [Fact]
    public async Task ImportPipeline_And_FactoryIsolation_And_ContextRevocation_EnforcedEndToEnd()
    {
        await using var api = _pg.CreateApiFactory();
        using var admin = api.CreateAdminClient();

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var facACode = $"PLANT_A_{suffix}";
        var facBCode = $"PLANT_B_{suffix}";

        // 1. Import two isolated factories via JSON
        var importFactoriesJson = JsonSerializer.Serialize(new[]
        {
            new FactoryImportRowDto(facACode, "Plant Alpha", "UTC", 10.0, 20.0, 2000, null, 100, 100, 13, 800, false),
            new FactoryImportRowDto(facBCode, "Plant Beta", "UTC", 15.0, 25.0, 2000, null, 100, 100, 13, 800, false)
        }, JsonOpts);

        var fRes = await admin.PostAsync("/api/v1/admin/import/factories?format=json",
            new StringContent(importFactoriesJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, fRes.StatusCode);

        // Lookup created factory IDs
        Guid facAId = Guid.Empty, facBId = Guid.Empty;
        await api.WithDbAsync(async db =>
        {
            facAId = await db.Factories.Where(f => f.Code == facACode).Select(f => f.Id).FirstAsync();
            facBId = await db.Factories.Where(f => f.Code == facBCode).Select(f => f.Id).FirstAsync();
        });

        // 2. Import locations via CSV (dry-run first, then commit)
        var locsCsv = $"""
            FactoryCode,Code,Name,LocationType,ZoneName,Latitude,Longitude,IsPickupAllowed,IsDropAllowed,IsActive
            {facACode},A_DOCK,Alpha Dock,Dock,Zone 1,10.0005,20.0005,true,true,true
            {facACode},A_BAY,Alpha Bay,Bay,Zone 2,10.0015,20.0015,true,true,true
            {facBCode},B_DOCK,Beta Dock,Dock,Zone 1,15.0005,25.0005,true,true,true
            """;

        var dryRunRes = await admin.PostAsync("/api/v1/admin/import/factorylocations?format=csv&dryRun=true",
            new StringContent(locsCsv, Encoding.UTF8, "text/csv"));
        var dryDto = await dryRunRes.Content.ReadFromJsonAsync<ImportResultDto>(JsonOpts);
        Assert.Equal("PREVIEW_COMPLETED", dryDto!.Status);
        Assert.Equal(3, dryDto.AcceptedRows);

        var commitRes = await admin.PostAsync("/api/v1/admin/import/factorylocations?format=csv&dryRun=false",
            new StringContent(locsCsv, Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.OK, commitRes.StatusCode);

        // 3. Provision User Portal token strictly for Factory A
        var provRes = await admin.PostAsJsonAsync("/api/v1/admin/provisioning/contexts",
            new ProvisionTokenRequestDto(facAId, "USER_PORTAL", null, $"KIOSK-{suffix}", 24));
        Assert.Equal(HttpStatusCode.Created, provRes.StatusCode);
        var provDto = await provRes.Content.ReadFromJsonAsync<ProvisionTokenResponseDto>(JsonOpts);

        // 4. Unauthenticated request fails 401
        using var anonClient = api.CreateClient();
        var anonResp = await anonClient.GetAsync("/api/v1/factory/locations");
        Assert.Equal(HttpStatusCode.Unauthorized, anonResp.StatusCode);

        // 5. Authorized Factory A user sees ONLY Factory A locations
        using var userAClient = api.CreateContextClient(provDto!.Token);
        var locsRes = await userAClient.GetFromJsonAsync<List<FactoryLocationDto>>("/api/v1/factory/locations", JsonOpts);
        Assert.Equal(2, locsRes!.Count);
        Assert.DoesNotContain(locsRes, l => l.Code == "B_DOCK");

        // 6. Client attempting to spoof X-Factory-Id for Factory B is rejected with 403 Forbidden
        using var spoofReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/factory/locations");
        spoofReq.Headers.Add("X-Factory-Id", facBId.ToString());
        var spoofResp = await userAClient.SendAsync(spoofReq);
        Assert.Equal(HttpStatusCode.Forbidden, spoofResp.StatusCode);

        // 7. Revoke token -> subsequent requests fail 401
        var revResp = await admin.DeleteAsync($"/api/v1/admin/provisioning/contexts/{provDto.ProvisionedContextId}?factoryId={facAId}");
        Assert.Equal(HttpStatusCode.NoContent, revResp.StatusCode);

        var afterRevoke = await userAClient.GetAsync("/api/v1/factory/context");
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
    }
}
