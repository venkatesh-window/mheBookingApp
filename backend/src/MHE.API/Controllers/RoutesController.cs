using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MHE.Application.DTOs;
using MHE.Application.Modules.Routing;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/routes")]
public sealed class RoutesController : ControllerBase
{
    private readonly BookingRoutingService _routingService;

    public RoutesController(BookingRoutingService routingService) => _routingService = routingService;

    [HttpGet("bookings/{bookingId:guid}/active")]
    public async Task<ActionResult<RouteDetailsDto>> GetActiveRouteForBooking(Guid bookingId, CancellationToken ct) =>
        Ok(await _routingService.GetActiveRouteAsync(bookingId, ct));

    [HttpPost("bookings/{bookingId:guid}/calculate")]
    public async Task<ActionResult<RouteDetailsDto>> CalculateRouteForBooking(
        Guid bookingId,
        [FromBody] CalculateRouteRequestDto? request,
        CancellationToken ct) =>
        Ok(await _routingService.CalculateOrRecalculateAsync(
            bookingId,
            request,
            isRecalculation: false,
            triggerReason: "EXPLICIT_CALCULATION",
            ct));

    [HttpPost("bookings/{bookingId:guid}/recalculate")]
    public async Task<ActionResult<RouteDetailsDto>> RecalculateRouteForBooking(
        Guid bookingId,
        [FromBody] CalculateRouteRequestDto? request,
        CancellationToken ct) =>
        Ok(await _routingService.CalculateOrRecalculateAsync(
            bookingId,
            request,
            isRecalculation: true,
            triggerReason: "EXPLICIT_RECALCULATION",
            ct));

    [HttpGet("{routeId:guid}")]
    public async Task<ActionResult<RouteDetailsDto>> GetRouteById(Guid routeId, CancellationToken ct) =>
        Ok(await _routingService.GetRouteByIdAsync(routeId, ct));
}
