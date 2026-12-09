using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Assignment;
using MHE.Application.Modules.Bookings;
using MHE.Application.Modules.Drivers;
using MHE.Application.Modules.Tracking;
using MHE.Application.Modules.Verification;
using MHE.Domain.Enums;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/driver")]
public sealed class DriverController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly DriverOperationsService _driverService;
    private readonly AtomicBookingAcceptanceService _acceptanceService;
    private readonly BookingService _bookingService;
    private readonly PickupAndDeliveryService _verificationService;
    private readonly IIdempotencyService _idempotency;
    private readonly ICurrentFactoryContext _context;

    public DriverController(
        DriverOperationsService driverService,
        AtomicBookingAcceptanceService acceptanceService,
        BookingService bookingService,
        PickupAndDeliveryService verificationService,
        IIdempotencyService idempotency,
        ICurrentFactoryContext context)
    {
        _driverService = driverService;
        _acceptanceService = acceptanceService;
        _bookingService = bookingService;
        _verificationService = verificationService;
        _idempotency = idempotency;
        _context = context;
    }

    [HttpGet("profile")]
    public async Task<ActionResult<DriverProfileDto>> GetProfile(CancellationToken ct) =>
        Ok(await _driverService.GetProfileAsync(ct));

    [HttpPut("availability")]
    public async Task<ActionResult<DriverProfileDto>> UpdateAvailability(
        [FromBody] UpdateDriverAvailabilityRequestDto request,
        CancellationToken ct) =>
        Ok(await _driverService.UpdateAvailabilityAsync(request, ct));

    [HttpGet("requests/pending")]
    public async Task<ActionResult<IReadOnlyList<IncomingBookingRequestDto>>> GetPendingRequests(CancellationToken ct) =>
        Ok(await _driverService.GetPendingRequestsAsync(ct));

    [HttpPost("bookings/{bookingId:guid}/accept")]
    public async Task<ActionResult<AcceptBookingResponseDto>> AcceptBooking(Guid bookingId, CancellationToken ct)
    {
        var idempKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(idempKey) && _context.HasFactoryScope)
        {
            var reqHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{_context.DriverId}:{bookingId}")));
            var (replayed, statusCode, json) = await _idempotency.TryGetExistingAsync(
                _context.FactoryId,
                "ACCEPT_BOOKING",
                idempKey,
                reqHash,
                ct);

            if (replayed)
                return new ContentResult { StatusCode = statusCode, ContentType = "application/json", Content = json };

            var accepted = await _acceptanceService.AcceptAsync(bookingId, ct);
            await _idempotency.SaveResultAsync(
                _context.FactoryId,
                "ACCEPT_BOOKING",
                idempKey,
                reqHash,
                StatusCodes.Status200OK,
                accepted,
                TimeSpan.FromHours(12),
                ct);
            return Ok(accepted);
        }

        return Ok(await _acceptanceService.AcceptAsync(bookingId, ct));
    }

    [HttpPost("bookings/{bookingId:guid}/reject")]
    public async Task<IActionResult> RejectBooking(
        Guid bookingId,
        [FromBody] RejectBookingRequestDto? request,
        CancellationToken ct)
    {
        await _acceptanceService.RejectAsync(bookingId, request ?? new RejectBookingRequestDto(null), ct);
        return Ok(new { bookingId, status = "REJECTED" });
    }

    [HttpPost("bookings/{bookingId:guid}/reports")]
    public async Task<IActionResult> ReportIssue(
        Guid bookingId,
        [FromBody] IssueReportRequestDto request,
        CancellationToken ct)
    {
        await _bookingService.ReportIssueAsync(bookingId, DelayReportSource.Driver, request.Category, request.Description, ct);
        return Accepted(new { bookingId, status = "REPORTED" });
    }

    [HttpPost("bookings/{bookingId:guid}/start-pickup-route")]
    public async Task<ActionResult<BookingResponseDto>> StartPickupRoute(
        Guid bookingId,
        [FromBody] StartPickupRouteRequestDto? request,
        CancellationToken ct) =>
        Ok(await _verificationService.StartPickupRouteAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/arrive-pickup")]
    public async Task<ActionResult<ArriveAtPickupResponseDto>> ArriveAtPickup(
        Guid bookingId,
        [FromBody] DriverArrivalRequestDto request,
        CancellationToken ct) =>
        Ok(await _verificationService.ArriveAtPickupAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/verify-otp")]
    [EnableRateLimiting("otp-verify")]
    public async Task<ActionResult<VerifyPickupOtpResponseDto>> VerifyPickupOtp(
        Guid bookingId,
        [FromBody] VerifyPickupOtpRequestDto request,
        CancellationToken ct) =>
        Ok(await _verificationService.VerifyPickupOtpAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/arrive-destination")]
    public async Task<ActionResult<ArriveAtDestinationResponseDto>> ArriveAtDestination(
        Guid bookingId,
        [FromBody] DriverArrivalRequestDto request,
        CancellationToken ct) =>
        Ok(await _verificationService.ArriveAtDestinationAsync(bookingId, request, ct));

    [HttpPost("bookings/{bookingId:guid}/deliver")]
    public async Task<ActionResult<DeliveryCompletionResponseDto>> CompleteDelivery(
        Guid bookingId,
        [FromBody] CompleteDeliveryRequestDto request,
        CancellationToken ct) =>
        Ok(await _verificationService.CompleteDeliveryByDriverAsync(bookingId, request, ct));
}

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/tracking")]
public sealed class TrackingController : ControllerBase
{
    private readonly TrackingIngestionService _tracking;
    private readonly IIdempotencyService _idempotency;
    private readonly ICurrentFactoryContext _context;

    public TrackingController(
        TrackingIngestionService tracking,
        IIdempotencyService idempotency,
        ICurrentFactoryContext context)
    {
        _tracking = tracking;
        _idempotency = idempotency;
        _context = context;
    }

    [HttpPost("location")]
    [HttpPost("locations")]
    public async Task<ActionResult<BatchLocationSyncResponseDto>> RecordSingle(
        [FromBody] RecordLocationRequestDto point,
        CancellationToken ct) =>
        Ok(await _tracking.RecordBatchAsync(new BatchLocationSyncRequestDto([point]), isOfflineSynced: false, ct));

    [HttpPost("location/batch")]
    [HttpPost("locations/batch")]
    public async Task<ActionResult<BatchLocationSyncResponseDto>> RecordBatch(
        [FromBody] BatchLocationSyncRequestDto batch,
        CancellationToken ct)
    {
        var idempKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(idempKey) && _context.HasFactoryScope)
        {
            var reqHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(batch))));
            var (replayed, statusCode, json) = await _idempotency.TryGetExistingAsync(
                _context.FactoryId,
                "TRACKING_BATCH",
                idempKey,
                reqHash,
                ct);
            if (replayed)
                return new ContentResult { StatusCode = statusCode, ContentType = "application/json", Content = json };

            var res = await _tracking.RecordBatchAsync(batch, isOfflineSynced: true, ct);
            await _idempotency.SaveResultAsync(_context.FactoryId, "TRACKING_BATCH", idempKey, reqHash, 200, res, TimeSpan.FromHours(12), ct);
            return Ok(res);
        }

        return Ok(await _tracking.RecordBatchAsync(batch, isOfflineSynced: true, ct));
    }

    [HttpGet("bookings/{bookingId:guid}")]
    [HttpGet("bookings/{bookingId:guid}/latest")]
    public async Task<ActionResult<TrackingSnapshotDto>> GetBookingTracking(Guid bookingId, CancellationToken ct) =>
        Ok(await _tracking.GetBookingTrackingSnapshotAsync(bookingId, ct));

    [HttpGet("bookings/{bookingId:guid}/history")]
    public async Task<ActionResult<IReadOnlyList<DriverLocationHistoryItemDto>>> GetBookingTrackingHistory(
        Guid bookingId,
        [FromQuery] int limit = 100,
        CancellationToken ct = default) =>
        Ok(await _tracking.GetBookingTrackingHistoryAsync(bookingId, limit, ct));
}
