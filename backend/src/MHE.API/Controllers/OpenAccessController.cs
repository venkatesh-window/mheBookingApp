using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MHE.Infrastructure.Persistence;
using MHE.Infrastructure.Security;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/open")]
public sealed class OpenAccessController : ControllerBase
{
    private readonly MheDbContext _db;
    private readonly IOptions<ContextAuthOptions> _authOptions;

    public OpenAccessController(MheDbContext db, IOptions<ContextAuthOptions> authOptions)
    {
        _db = db;
        _authOptions = authOptions;
    }

    [HttpGet("bootstrap")]
    public async Task<ActionResult<OpenBootstrapDto>> GetBootstrap(
        [FromQuery] Guid? factoryId = null,
        CancellationToken ct = default)
    {
        if (_authOptions.Value.RequireAuthentication)
        {
            return Ok(new OpenBootstrapDto(true, [], []));
        }

        var factories = await _db.Factories
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(f => f.IsActive)
            .OrderBy(f => f.CreatedAt)
            .Select(f => new OpenFactoryOptionDto(
                f.Id,
                f.Code,
                f.Name,
                f.CenterLatitude,
                f.CenterLongitude))
            .ToListAsync(ct);

        var targetFactoryId = factoryId.HasValue && factories.Any(f => f.Id == factoryId.Value)
            ? factoryId.Value
            : (factories.Count > 0 ? factories[0].Id : Guid.Empty);

        var drivers = new List<OpenDriverOptionDto>();
        if (targetFactoryId != Guid.Empty)
        {
            var rawDrivers = await _db.DriverAvailabilities
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(d => d.FactoryId == targetFactoryId && d.Driver.IsActive)
                .OrderBy(d => d.Driver.DriverCode)
                .Select(d => new
                {
                    d.DriverId,
                    d.Driver.DriverCode,
                    d.Driver.DisplayName,
                    d.FactoryId,
                    d.Status
                })
                .ToListAsync(ct);

            drivers = rawDrivers
                .Select(d => new OpenDriverOptionDto(
                    d.DriverId,
                    d.DriverCode,
                    d.DisplayName,
                    d.FactoryId,
                    MHE.Domain.Enums.EnumFormatExtensions.ToSnakeUpper(d.Status)))
                .ToList();
        }

        return Ok(new OpenBootstrapDto(false, factories, drivers));
    }
}

public sealed record OpenBootstrapDto(
    bool AuthRequired,
    IReadOnlyList<OpenFactoryOptionDto> Factories,
    IReadOnlyList<OpenDriverOptionDto> Drivers);

public sealed record OpenFactoryOptionDto(
    Guid Id,
    string Code,
    string Name,
    double CenterLatitude,
    double CenterLongitude);

public sealed record OpenDriverOptionDto(
    Guid DriverId,
    string DriverCode,
    string DisplayName,
    Guid FactoryId,
    string AvailabilityStatus);
