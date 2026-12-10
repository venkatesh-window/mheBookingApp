using Microsoft.Extensions.Logging.Abstractions;
using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Application.Modules.Dispatch;
using MHE.Application.Modules.Notifications;
using MHE.Domain.Enums;

namespace MHE.UnitTests;

public sealed class DynamicDispatchEngineTests
{
    [Fact]
    public async Task ProcessDueExpansions_ExpandsBy100mEvery13Seconds_UntilMaxRadiusMarksDriverNotFound()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var factoryId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var driver1 = new EligibleDriverCandidate(Guid.NewGuid(), "D1", 0.001, 0.0, 120.0);

        var repo = new InMemoryDispatchRepo(new DueDispatchBooking(
            bookingId,
            "CAT-TEST-01",
            factoryId,
            Guid.NewGuid(),
            "FL3T",
            "Forklift",
            null,
            1,
            100,
            clock.UtcNow,
            0.0,
            0.0,
            new BookingLocationDto("PICKUP", null, "Dock A", 0.0, 0.0),
            new BookingLocationDto("DROP", null, "Bay B", 0.002, 0.002),
            InitialRadiusMeters: 100,
            RadiusIncrementMeters: 100,
            ExpansionIntervalSeconds: 13,
            MaxRadiusMeters: 300,
            DriverHeartbeatTtlSeconds: 120,
            ReNotifyAfterRejection: false),
            new Dictionary<int, List<EligibleDriverCandidate>>
            {
                [100] = [],
                [200] = [driver1],
                [300] = [driver1]
            });

        var notifier = new RecordingNotifier();
        var engine = new DynamicDispatchEngine(repo, notifier, clock, new NullAuditLogger(), NullLogger<DynamicDispatchEngine>.Instance);

        // Step 1: T = 0s initial sweep at 100m -> 0 drivers
        await engine.ProcessImmediateSweepAsync(bookingId);
        Assert.Equal(100, repo.CurrentRadius);
        Assert.Empty(notifier.OffersSent);

        // Step 2: Advance +13s -> expands to 200m, notifies driver1 once
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();
        Assert.Equal(200, repo.CurrentRadius);
        Assert.Single(notifier.OffersSent);
        Assert.Equal(driver1.DriverId, notifier.OffersSent[0].DriverId);

        // Step 3: Advance +13s -> expands to 300m, driver1 must NOT be re-notified
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();
        Assert.Equal(300, repo.CurrentRadius);
        Assert.Single(notifier.OffersSent);

        // Step 4: Advance +13s -> exceeds MaxRadiusMeters (300m) -> DRIVER_NOT_FOUND
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();
        Assert.True(repo.MarkedDriverNotFound);
        Assert.Contains(bookingId, notifier.NoDriverFoundBookings);
    }

    [Fact]
    public async Task ProcessDueExpansions_WhenUnlimitedSearchEnabled_NeverExpiresAndMatchesLateDriver()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        var factoryId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var lateDriver = new EligibleDriverCandidate(Guid.NewGuid(), "D_LATE", 0.001, 0.0, 150.0);

        var byRadius = new Dictionary<int, List<EligibleDriverCandidate>>
        {
            [100] = [],
            [200] = [],
            [300] = []
        };

        var repo = new InMemoryDispatchRepo(new DueDispatchBooking(
            bookingId,
            "CAT-UNLIM-01",
            factoryId,
            Guid.NewGuid(),
            "FORKLIFT",
            "Forklift",
            null,
            1,
            100,
            clock.UtcNow,
            0.0,
            0.0,
            new BookingLocationDto("PICKUP", null, "Pt ware house", 0.0, 0.0),
            new BookingLocationDto("DROP", null, "Sfo dock", 0.002, 0.002),
            InitialRadiusMeters: 100,
            RadiusIncrementMeters: 100,
            ExpansionIntervalSeconds: 13,
            MaxRadiusMeters: 300,
            DriverHeartbeatTtlSeconds: 86400,
            ReNotifyAfterRejection: false),
            byRadius);

        var notifier = new RecordingNotifier();
        var engine = new DynamicDispatchEngine(
            repo,
            notifier,
            clock,
            new NullAuditLogger(),
            NullLogger<DynamicDispatchEngine>.Instance,
            dispatchOptions: new DispatchOptions { UnlimitedSearchUntilAccepted = true });

        await engine.ProcessImmediateSweepAsync(bookingId);
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync(); // 200m
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync(); // 300m

        // Exceed MaxRadiusMeters multiple intervals -> MUST NOT mark DRIVER_NOT_FOUND
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();

        Assert.False(repo.MarkedDriverNotFound);
        Assert.Equal(300, repo.CurrentRadius);
        Assert.Empty(notifier.NoDriverFoundBookings);

        // Late operator checks in after max radius ticks -> receives offer cleanly
        byRadius[300] = [lateDriver];
        clock.AdvanceSeconds(13);
        await engine.ProcessDueExpansionsAsync();

        Assert.Single(notifier.OffersSent);
        Assert.Equal(lateDriver.DriverId, notifier.OffersSent[0].DriverId);
    }

    private sealed class TestClock : IClock
    {
        public DateTimeOffset UtcNow { get; private set; }
        public TestClock(DateTimeOffset start) => UtcNow = start;
        public void AdvanceSeconds(int seconds) => UtcNow = UtcNow.AddSeconds(seconds);
    }

    private sealed class NullAuditLogger : IAuditLogger
    {
        public Task LogAsync(Guid factoryId, ActorType actorType, string actorId, string action, string entityType, string entityId, string outcome = "SUCCESS", object? metadata = null, string? correlationId = null, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingNotifier : IRealtimeNotifier
    {
        public List<(Guid DriverId, IncomingBookingRequestDto Offer)> OffersSent { get; } = [];
        public List<Guid> NoDriverFoundBookings { get; } = [];

        public Task NotifyNewBookingRequestAsync(Guid factoryId, Guid driverId, IncomingBookingRequestDto offer, CancellationToken ct = default)
        {
            OffersSent.Add((driverId, offer));
            return Task.CompletedTask;
        }
        public Task NotifyBookingOfferClosedAsync(Guid factoryId, Guid driverId, BookingOfferClosedDto payload, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyBookingSearchProgressAsync(Guid factoryId, Guid bookingId, BookingSearchProgressDto progress, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyBookingAcceptedAsync(Guid factoryId, Guid bookingId, BookingResponseDto booking, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyBookingRejectedAsync(Guid factoryId, Guid bookingId, Guid driverId, string? reason, DateTimeOffset rejectedAtUtc, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyNoDriverFoundAsync(Guid factoryId, Guid bookingId, int finalRadiusMeters, CancellationToken ct = default)
        {
            NoDriverFoundBookings.Add(bookingId);
            return Task.CompletedTask;
        }
        public Task NotifyBookingStatusChangedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, BookingStatus? previousStatus, BookingStatus newStatus, DateTimeOffset occurredAtUtc, string? reason, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyDriverLocationUpdatedAsync(Guid factoryId, Guid bookingId, DriverLocationUpdatedDto location, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyRouteUpdatedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteUpdatedEventDto routeEvent, CancellationToken ct = default) => Task.CompletedTask;
        public Task NotifyRouteDeviationDetectedAsync(Guid factoryId, Guid bookingId, Guid? assignedDriverId, RouteDeviationDetectedDto deviationEvent, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class InMemoryDispatchRepo : IDispatchRepository
    {
        private DueDispatchBooking _booking;
        private readonly Dictionary<int, List<EligibleDriverCandidate>> _byRadius;
        private readonly HashSet<Guid> _notifiedDrivers = [];

        public int CurrentRadius => _booking.CurrentSearchRadiusMeters;
        public bool MarkedDriverNotFound { get; private set; }

        public InMemoryDispatchRepo(DueDispatchBooking booking, Dictionary<int, List<EligibleDriverCandidate>> byRadius)
        {
            _booking = booking;
            _byRadius = byRadius;
        }

        public Task<int> ReleaseDueScheduledBookingsAsync(DateTimeOffset utcNow, CancellationToken ct = default) => Task.FromResult(0);

        public Task<IReadOnlyList<DueDispatchBooking>> ClaimBookingsDueForSweepOrExpansionAsync(Guid? specificBookingId, DateTimeOffset utcNow, int batchSize, CancellationToken ct = default)
        {
            if (MarkedDriverNotFound) return Task.FromResult<IReadOnlyList<DueDispatchBooking>>([]);
            if (specificBookingId.HasValue || (_booking.NextRadiusExpansionAt.HasValue && _booking.NextRadiusExpansionAt <= utcNow))
                return Task.FromResult<IReadOnlyList<DueDispatchBooking>>([_booking]);
            return Task.FromResult<IReadOnlyList<DueDispatchBooking>>([]);
        }

        public Task<IReadOnlyList<EligibleDriverCandidate>> FindEligibleDriversAsync(DueDispatchBooking booking, int radiusMeters, DateTimeOffset utcNow, CancellationToken ct = default)
        {
            var list = _byRadius.TryGetValue(radiusMeters, out var found) ? found : [];
            return Task.FromResult<IReadOnlyList<EligibleDriverCandidate>>(list.Where(d => !_notifiedDrivers.Contains(d.DriverId)).ToList());
        }

        public Task<(int NewlyNotifiedCount, int TotalNotifiedCount)> RecordDriverNotificationsAndAdvanceAsync(
            DueDispatchBooking booking,
            int appliedRadiusMeters,
            DateTimeOffset nextExpansionAt,
            IReadOnlyList<EligibleDriverCandidate> newlyMatchedDrivers,
            DateTimeOffset utcNow,
            CancellationToken ct = default)
        {
            foreach (var d in newlyMatchedDrivers) _notifiedDrivers.Add(d.DriverId);
            _booking = _booking with { CurrentSearchRadiusMeters = appliedRadiusMeters, NextRadiusExpansionAt = nextExpansionAt };
            return Task.FromResult((newlyMatchedDrivers.Count, _notifiedDrivers.Count));
        }

        public Task<bool> MarkDriverNotFoundAsync(Guid factoryId, Guid bookingId, int finalRadiusMeters, DateTimeOffset utcNow, CancellationToken ct = default)
        {
            MarkedDriverNotFound = true;
            return Task.FromResult(true);
        }
    }
}
