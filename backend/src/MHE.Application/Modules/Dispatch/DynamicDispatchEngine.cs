using Microsoft.Extensions.Logging;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Dispatch;

public sealed record EligibleDriverCandidate(
    Guid DriverId,
    string DriverCode,
    double Latitude,
    double Longitude,
    double DistanceMeters);

public sealed record DueDispatchBooking(
    Guid BookingId,
    string BookingReference,
    Guid FactoryId,
    Guid MheTypeId,
    string MheTypeCode,
    string MheTypeName,
    decimal? RequiredCapacityKg,
    int DispatchAttemptNumber,
    int CurrentSearchRadiusMeters,
    DateTimeOffset? NextRadiusExpansionAt,
    double PickupLatitude,
    double PickupLongitude,
    BookingLocationDto Pickup,
    BookingLocationDto Drop,
    int InitialRadiusMeters,
    int RadiusIncrementMeters,
    int ExpansionIntervalSeconds,
    int MaxRadiusMeters,
    double DriverHeartbeatTtlSeconds,
    bool ReNotifyAfterRejection);

public interface IDispatchRepository
{
    Task<int> ReleaseDueScheduledBookingsAsync(DateTimeOffset utcNow, CancellationToken ct = default);
    Task<IReadOnlyList<DueDispatchBooking>> ClaimBookingsDueForSweepOrExpansionAsync(
        Guid? specificBookingId,
        DateTimeOffset utcNow,
        int batchSize,
        CancellationToken ct = default);

    Task<IReadOnlyList<EligibleDriverCandidate>> FindEligibleDriversAsync(
        DueDispatchBooking booking,
        int radiusMeters,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<(int NewlyNotifiedCount, int TotalNotifiedCount)> RecordDriverNotificationsAndAdvanceAsync(
        DueDispatchBooking booking,
        int appliedRadiusMeters,
        DateTimeOffset nextExpansionAt,
        IReadOnlyList<EligibleDriverCandidate> newlyMatchedDrivers,
        DateTimeOffset utcNow,
        CancellationToken ct = default);

    Task<bool> MarkDriverNotFoundAsync(
        Guid factoryId,
        Guid bookingId,
        int finalRadiusMeters,
        DateTimeOffset utcNow,
        CancellationToken ct = default);
}

public sealed class DispatchOptions
{
    public const string SectionName = "Dispatch";
    public bool UnlimitedSearchUntilAccepted { get; set; } = false;
}

public sealed class DynamicDispatchEngine
{
    private readonly IDispatchRepository _dispatchRepo;
    private readonly IRealtimeNotifier _notifier;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;
    private readonly ILogger<DynamicDispatchEngine> _logger;
    private readonly IOperationalAlertService? _alertService;
    private readonly DispatchOptions _dispatchOptions;

    public DynamicDispatchEngine(
        IDispatchRepository dispatchRepo,
        IRealtimeNotifier notifier,
        IClock clock,
        IAuditLogger audit,
        ILogger<DynamicDispatchEngine> logger,
        IOperationalAlertService? alertService = null,
        DispatchOptions? dispatchOptions = null)
    {
        _dispatchRepo = dispatchRepo;
        _notifier = notifier;
        _clock = clock;
        _audit = audit;
        _logger = logger;
        _alertService = alertService;
        _dispatchOptions = dispatchOptions ?? new DispatchOptions();
    }

    public async Task<int> ProcessScheduledReleasesAsync(CancellationToken ct = default)
    {
        return await _dispatchRepo.ReleaseDueScheduledBookingsAsync(_clock.UtcNow, ct);
    }

    public async Task<int> ProcessImmediateSweepAsync(Guid bookingId, CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var due = await _dispatchRepo.ClaimBookingsDueForSweepOrExpansionAsync(bookingId, now, 1, ct);
        var processed = 0;
        foreach (var item in due)
        {
            await ExecuteSweepStepAsync(item, isInitialSweep: true, now, ct);
            processed++;
        }
        return processed;
    }

    public async Task<int> ProcessDueExpansionsAsync(CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var due = await _dispatchRepo.ClaimBookingsDueForSweepOrExpansionAsync(null, now, 50, ct);
        var processed = 0;
        foreach (var item in due)
        {
            await ExecuteSweepStepAsync(item, isInitialSweep: false, now, ct);
            processed++;
        }
        return processed;
    }

    private async Task ExecuteSweepStepAsync(
        DueDispatchBooking booking,
        bool isInitialSweep,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var targetRadius = isInitialSweep
            ? booking.CurrentSearchRadiusMeters
            : booking.CurrentSearchRadiusMeters + booking.RadiusIncrementMeters;

        if (targetRadius > booking.MaxRadiusMeters)
        {
            if (_dispatchOptions.UnlimitedSearchUntilAccepted)
            {
                // Keep searching continuously at full campus radius until an operator accepts or user cancels.
                targetRadius = booking.MaxRadiusMeters;
            }
            else
            {
                var expired = await _dispatchRepo.MarkDriverNotFoundAsync(
                    booking.FactoryId,
                    booking.BookingId,
                    booking.CurrentSearchRadiusMeters,
                    now,
                    ct);

                if (expired)
                {
                    await _notifier.NotifyNoDriverFoundAsync(booking.FactoryId, booking.BookingId, booking.CurrentSearchRadiusMeters, ct);
                    await _notifier.NotifyBookingStatusChangedAsync(
                        booking.FactoryId,
                        booking.BookingId,
                        null,
                        BookingStatus.SearchingForDriver,
                        BookingStatus.DriverNotFound,
                        now,
                        $"No driver accepted within maximum radius {booking.MaxRadiusMeters}m",
                        ct);
                    await _audit.LogAsync(
                        booking.FactoryId,
                        ActorType.SystemWorker,
                        "DYNAMIC_DISPATCH",
                        "BOOKING_DRIVER_NOT_FOUND",
                        "Booking",
                        booking.BookingId.ToString(),
                        metadata: new { finalRadius = booking.CurrentSearchRadiusMeters },
                        ct: ct);

                    if (_alertService is not null)
                    {
                        await _alertService.RaiseOrIncrementAsync(
                            booking.FactoryId,
                            OperationalAlertType.NoDriverFound,
                            AlertSeverity.Warning,
                            $"NODRV:{booking.BookingId}",
                            $"No driver found for {booking.BookingReference}",
                            $"Dynamic dispatch reached max radius ({booking.MaxRadiusMeters}m) without acceptance.",
                            booking.BookingId,
                            null,
                            null,
                            null,
                            new { booking.MaxRadiusMeters },
                            ct);
                    }
                }
                return;
            }
        }

        var nextExpansionAt = isInitialSweep
            ? (booking.NextRadiusExpansionAt ?? now.AddSeconds(booking.ExpansionIntervalSeconds))
            : (booking.NextRadiusExpansionAt ?? now).AddSeconds(booking.ExpansionIntervalSeconds);

        if (nextExpansionAt <= now)
            nextExpansionAt = now.AddSeconds(booking.ExpansionIntervalSeconds);

        var candidates = await _dispatchRepo.FindEligibleDriversAsync(booking, targetRadius, now, ct);

        var (_, totalNotified) = await _dispatchRepo.RecordDriverNotificationsAndAdvanceAsync(
            booking,
            targetRadius,
            nextExpansionAt,
            candidates,
            now,
            ct);

        _logger.LogInformation(
            "Dispatch sweep for booking {BookingReference} ({BookingId}) at radius {Radius}m: {NewDrivers} new eligible drivers notified (total {TotalNotified}).",
            booking.BookingReference,
            booking.BookingId,
            targetRadius,
            candidates.Count,
            totalNotified);

        foreach (var candidate in candidates)
        {
            var offer = new IncomingBookingRequestDto(
                booking.BookingId,
                booking.BookingReference,
                booking.FactoryId,
                booking.MheTypeId,
                booking.MheTypeCode,
                booking.MheTypeName,
                booking.RequiredCapacityKg,
                booking.Pickup,
                booking.Drop,
                Math.Round(candidate.DistanceMeters, 1),
                targetRadius,
                now,
                nextExpansionAt);

            await _notifier.NotifyNewBookingRequestAsync(booking.FactoryId, candidate.DriverId, offer, ct);
        }

        var progress = new BookingSearchProgressDto(
            booking.BookingId,
            booking.BookingReference,
            "SEARCHING_FOR_DRIVER",
            targetRadius,
            booking.MaxRadiusMeters,
            booking.ExpansionIntervalSeconds,
            nextExpansionAt,
            totalNotified);

        await _notifier.NotifyBookingSearchProgressAsync(booking.FactoryId, booking.BookingId, progress, ct);
    }
}
