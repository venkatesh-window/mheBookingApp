using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Factories;
using MHE.Application.Modules.Mhe;
using MHE.Application.Modules.Verification;
using MHE.Domain.Enums;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/factory")]
public sealed class FactoryController : ControllerBase
{
    private readonly FactoryQueryService _service;

    public FactoryController(FactoryQueryService service) => _service = service;

    [HttpGet("context")]
    public async Task<ActionResult<FactoryContextDto>> GetContext(CancellationToken ct) =>
        Ok(await _service.GetAuthorizedFactoryContextAsync(ct));

    [HttpGet("locations")]
    public async Task<ActionResult<IReadOnlyList<FactoryLocationDto>>> GetLocations(
        [FromQuery] string? search,
        [FromQuery] string? role,
        CancellationToken ct) =>
        Ok(await _service.GetLocationsAsync(search, role, ct));

    [HttpGet("roads")]
    public async Task<ActionResult<IReadOnlyList<FactoryRoadSegmentDto>>> GetRoads(CancellationToken ct) =>
        Ok(await _service.GetRoadsAsync(ct));
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/mhe")]
public sealed class MheController : ControllerBase
{
    private readonly MheCatalogService _service;

    public MheController(MheCatalogService service) => _service = service;

    [HttpGet("types")]
    public async Task<ActionResult<IReadOnlyList<MheTypeSummaryDto>>> GetTypes(CancellationToken ct) =>
        Ok(await _service.GetFactoryMheTypesAsync(ct));

    [HttpGet("availability")]
    public async Task<ActionResult<ScheduledAvailabilityResponseDto>> SearchScheduledAvailability(
        [FromQuery] DateTimeOffset scheduledStartAt,
        [FromQuery] int durationMinutes = 30,
        [FromQuery] Guid? mheTypeId = null,
        [FromQuery] decimal? requiredCapacityKg = null,
        CancellationToken ct = default) =>
        Ok(await _service.SearchScheduledAvailabilityAsync(scheduledStartAt, durationMinutes, mheTypeId, requiredCapacityKg, ct));
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/bookings")]
public sealed class BookingsController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly BookingService _bookingService;
    private readonly PickupAndDeliveryService _verificationService;
    private readonly IIdempotencyService _idempotency;
    private readonly ICurrentFactoryContext _context;

    public BookingsController(
        BookingService bookingService,
        PickupAndDeliveryService verificationService,
        IIdempotencyService idempotency,
        ICurrentFactoryContext context)
    {
        _bookingService = bookingService;
        _verificationService = verificationService;
        _idempotency = idempotency;
        _context = context;
    }

    [HttpPost]
    public async Task<ActionResult<BookingResponseDto>> CreateBooking(
        [FromBody] CreateBookingRequestDto request,
        CancellationToken ct)
    {
        var idempKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(idempKey) && _context.HasFactoryScope)
        {
            var reqHash = ComputeHash(request);
            var (replayed, statusCode, json) = await _idempotency.TryGetExistingAsync(
                _context.FactoryId,
                "CREATE_BOOKING",
                idempKey,
                reqHash,
                ct);

            if (replayed)
                return new ContentResult { StatusCode = statusCode, ContentType = "application/json", Content = json };

            var created = await _bookingService.CreateBookingAsync(request, ct);
            await _idempotency.SaveResultAsync(
                _context.FactoryId,
                "CREATE_BOOKING",
                idempKey,
                reqHash,
                StatusCodes.Status201Created,
                created,
                TimeSpan.FromHours(24),
                ct);
            return CreatedAtAction(nameof(GetBooking), new { bookingId = created.BookingId, version = "1" }, created);
        }

        var result = await _bookingService.CreateBookingAsync(request, ct);
        return CreatedAtAction(nameof(GetBooking), new { bookingId = result.BookingId, version = "1" }, result);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BookingResponseDto>>> ListBookings(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        Ok(await _bookingService.ListBookingsAsync(status, page, pageSize, ct));

    [HttpGet("{bookingId:guid}")]
    public async Task<ActionResult<BookingResponseDto>> GetBooking(Guid bookingId, CancellationToken ct) =>
        Ok(await _bookingService.GetBookingAsync(bookingId, ct));

    [HttpGet("{bookingId:guid}/available-vehicles")]
    public async Task<ActionResult<IReadOnlyList<SearchingAvailableVehicleDto>>> GetAvailableVehicles(
        Guid bookingId,
        CancellationToken ct) =>
        Ok(await _bookingService.GetAvailableVehiclesAsync(bookingId, ct));

    [HttpPost("{bookingId:guid}/cancel")]
    public async Task<ActionResult<BookingResponseDto>> CancelBooking(
        Guid bookingId,
        [FromBody] CancelBookingRequestDto request,
        CancellationToken ct) =>
        Ok(await _bookingService.CancelBookingAsync(bookingId, request, ct));

    [HttpPost("{bookingId:guid}/retry")]
    public async Task<ActionResult<BookingResponseDto>> RetryBooking(Guid bookingId, CancellationToken ct) =>
        Ok(await _bookingService.RetryBookingAsync(bookingId, ct));

    [HttpPost("{bookingId:guid}/reports")]
    public async Task<IActionResult> ReportIssue(
        Guid bookingId,
        [FromBody] IssueReportRequestDto request,
        CancellationToken ct)
    {
        await _bookingService.ReportIssueAsync(bookingId, DelayReportSource.User, request.Category, request.Description, ct);
        return Accepted(new { bookingId, status = "REPORTED" });
    }

    [HttpGet("{bookingId:guid}/pickup-otp")]
    public async Task<ActionResult<UserPickupOtpResponseDto>> GetPickupOtp(Guid bookingId, CancellationToken ct) =>
        Ok(await _verificationService.GetPickupOtpForUserAsync(bookingId, ct));

    [HttpPost("{bookingId:guid}/resend-otp")]
    [EnableRateLimiting("otp-resend")]
    public async Task<ActionResult<UserPickupOtpResponseDto>> ResendPickupOtp(Guid bookingId, CancellationToken ct) =>
        Ok(await _verificationService.ResendPickupOtpAsync(bookingId, ct));

    [HttpPost("{bookingId:guid}/confirm-delivery")]
    public async Task<ActionResult<DeliveryCompletionResponseDto>> ConfirmDelivery(
        Guid bookingId,
        [FromBody] ConfirmDeliveryRequestDto? request,
        CancellationToken ct) =>
        Ok(await _verificationService.ConfirmDeliveryByUserAsync(bookingId, request, ct));

    private static string ComputeHash(object obj) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj, JsonOpts))));
}

public sealed record IssueReportRequestDto(string Category, string Description);
