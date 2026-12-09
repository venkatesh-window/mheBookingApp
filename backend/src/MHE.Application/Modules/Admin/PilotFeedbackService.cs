using MHE.Application.Common;
using MHE.Application.DTOs;
using MHE.Domain.Entities;
using MHE.Domain.Enums;

namespace MHE.Application.Modules.Admin;

public interface IPilotFeedbackRepository
{
    Task<Booking?> FindBookingByReferenceAsync(Guid factoryId, string bookingReference, CancellationToken ct = default);
    Task AddFeedbackAsync(PilotFeedback entity, CancellationToken ct = default);
    Task<IReadOnlyList<PilotFeedback>> ListFeedbackAsync(Guid factoryId, PilotFeedbackStatus? status, PilotFeedbackCategory? category, int page, int pageSize, CancellationToken ct = default);
    Task<PilotFeedback?> GetFeedbackByIdAsync(Guid factoryId, Guid feedbackId, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

public sealed class PilotFeedbackService
{
    private readonly IPilotFeedbackRepository _repo;
    private readonly ICurrentFactoryContext _context;
    private readonly AdminAccessGuard _guard;
    private readonly IOperationalAlertService _alertService;
    private readonly IAuditLogger _audit;
    private readonly IClock _clock;

    public PilotFeedbackService(
        IPilotFeedbackRepository repo,
        ICurrentFactoryContext context,
        AdminAccessGuard guard,
        IOperationalAlertService alertService,
        IAuditLogger audit,
        IClock clock)
    {
        _repo = repo;
        _context = context;
        _guard = guard;
        _alertService = alertService;
        _audit = audit;
        _clock = clock;
    }

    public async Task<PilotFeedbackDto> SubmitFeedbackAsync(
        CreatePilotFeedbackRequestDto request,
        string environmentName,
        CancellationToken ct = default)
    {
        if (!_context.IsAuthenticated || !_context.HasFactoryScope)
            throw new AppDomainException("FACTORY_CONTEXT_REQUIRED", "An authorized factory context token is required.", 401);

        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Description))
            throw new AppDomainException("FEEDBACK_CONTENT_REQUIRED", "Feedback title and description are required.", 400);

        if (!EnumFormatExtensions.TryParseSnake<PilotFeedbackCategory>(request.Category, out var category))
            throw new AppDomainException("INVALID_FEEDBACK_CATEGORY", $"Unsupported pilot feedback category '{request.Category}'.", 400);

        if (!EnumFormatExtensions.TryParseSnake<AlertSeverity>(request.Severity, out var severity))
            severity = AlertSeverity.Warning;

        Guid? bookingId = null;
        string? normalizedRef = null;
        if (!string.IsNullOrWhiteSpace(request.BookingReference))
        {
            var refKey = request.BookingReference.Trim();
            var booking = await _repo.FindBookingByReferenceAsync(_context.FactoryId, refKey, ct)
                ?? throw new AppDomainException("BOOKING_NOT_FOUND", $"Booking reference '{refKey}' was not found in your factory.", 404);
            bookingId = booking.Id;
            normalizedRef = booking.BookingReference;
        }

        var source = _context.ContextType switch
        {
            ContextType.DriverPortal => PilotFeedbackSource.DriverPortal,
            ContextType.FactoryAdmin => PilotFeedbackSource.AdminPortal,
            _ => PilotFeedbackSource.UserPortal
        };

        var actor = _context.DriverId?.ToString() ?? _context.DeviceOrStationCode ?? (_context.ContextType?.ToSnakeUpper() ?? "PORTAL");
        var now = _clock.UtcNow;

        var entity = new PilotFeedback
        {
            FactoryId = _context.FactoryId,
            BookingId = bookingId,
            BookingReference = normalizedRef,
            Source = source,
            Category = category,
            Severity = severity,
            Status = PilotFeedbackStatus.Open,
            ReporterActorId = actor,
            Title = request.Title.Trim()[..Math.Min(request.Title.Trim().Length, 200)],
            Description = request.Description.Trim()[..Math.Min(request.Description.Trim().Length, 2000)],
            EnvironmentLabel = string.IsNullOrWhiteSpace(environmentName) ? "Pilot" : environmentName,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _repo.AddFeedbackAsync(entity, ct);
        await _repo.SaveChangesAsync(ct);

        await _audit.LogAsync(
            _context.FactoryId,
            source == PilotFeedbackSource.DriverPortal ? ActorType.DriverPortal
                : source == PilotFeedbackSource.AdminPortal ? ActorType.FactoryAdmin : ActorType.UserPortal,
            actor,
            "PILOT_FEEDBACK_SUBMITTED",
            "PilotFeedback",
            entity.Id.ToString(),
            metadata: new { category = category.ToSnakeUpper(), severity = severity.ToSnakeUpper(), normalizedRef },
            ct: ct);

        if (severity == AlertSeverity.Critical)
        {
            await _alertService.RaiseOrIncrementAsync(
                _context.FactoryId,
                OperationalAlertType.SystemError,
                AlertSeverity.Critical,
                $"PILOTFB:{entity.Id:N}",
                $"Critical Pilot Feedback: {entity.Title}",
                entity.Description,
                bookingId,
                _context.DriverId,
                metadata: new { feedbackId = entity.Id, category = category.ToSnakeUpper(), bookingRef = normalizedRef },
                ct: ct);
        }

        return MapDto(entity);
    }

    public async Task<IReadOnlyList<PilotFeedbackDto>> ListForPortalAsync(int page = 1, int pageSize = 25, CancellationToken ct = default)
    {
        if (!_context.IsAuthenticated || !_context.HasFactoryScope)
            throw new AppDomainException("FACTORY_CONTEXT_REQUIRED", "An authorized factory context token is required.", 401);

        var rows = await _repo.ListFeedbackAsync(_context.FactoryId, null, null, Math.Max(1, page), Math.Clamp(pageSize, 1, 100), ct);
        return rows.Select(MapDto).ToList();
    }

    public async Task<IReadOnlyList<PilotFeedbackDto>> AdminListFeedbackAsync(
        Guid? requestedFactoryId,
        string? status,
        string? category,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "LIST_PILOT_FEEDBACK",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager, AdminRole.ReadOnlyAuditor);

        PilotFeedbackStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status) && EnumFormatExtensions.TryParseSnake(status, out PilotFeedbackStatus st))
            parsedStatus = st;

        PilotFeedbackCategory? parsedCategory = null;
        if (!string.IsNullOrWhiteSpace(category) && EnumFormatExtensions.TryParseSnake(category, out PilotFeedbackCategory cat))
            parsedCategory = cat;

        var rows = await _repo.ListFeedbackAsync(factoryId, parsedStatus, parsedCategory, Math.Max(1, page), Math.Clamp(pageSize, 1, 200), ct);
        return rows.Select(MapDto).ToList();
    }

    public async Task<PilotFeedbackDto> AdminReviewFeedbackAsync(
        Guid feedbackId,
        Guid? requestedFactoryId,
        ReviewPilotFeedbackRequestDto request,
        CancellationToken ct = default)
    {
        var factoryId = await _guard.AuthorizeAndResolveFactoryAsync(
            requestedFactoryId,
            "REVIEW_PILOT_FEEDBACK",
            ct,
            AdminRole.SuperAdmin, AdminRole.FactoryAdmin, AdminRole.DispatchOperator, AdminRole.FleetManager);

        if (!EnumFormatExtensions.TryParseSnake<PilotFeedbackStatus>(request.Status, out var newStatus))
            throw new AppDomainException("INVALID_FEEDBACK_STATUS", $"Unsupported status '{request.Status}'.", 400);

        var entity = await _repo.GetFeedbackByIdAsync(factoryId, feedbackId, ct)
            ?? throw new AppDomainException("FEEDBACK_NOT_FOUND", "Pilot feedback item not found.", 404);

        var now = _clock.UtcNow;
        entity.Status = newStatus;
        entity.ResolutionNotes = string.IsNullOrWhiteSpace(request.ResolutionNotes) ? entity.ResolutionNotes : request.ResolutionNotes.Trim();
        entity.ReviewedBy = _guard.CurrentActorLabel;
        entity.ReviewedAt = now;
        entity.UpdatedAt = now;

        await _repo.SaveChangesAsync(ct);

        await _audit.LogAsync(
            factoryId,
            ActorType.FactoryAdmin,
            _guard.CurrentActorLabel,
            "PILOT_FEEDBACK_REVIEWED",
            "PilotFeedback",
            entity.Id.ToString(),
            metadata: new { status = newStatus.ToSnakeUpper() },
            ct: ct);

        return MapDto(entity);
    }

    public static PilotFeedbackDto MapDto(PilotFeedback x) => new(
        x.Id,
        x.FactoryId,
        x.BookingId,
        x.BookingReference,
        x.Source.ToSnakeUpper(),
        x.Category.ToSnakeUpper(),
        x.Severity.ToSnakeUpper(),
        x.Status.ToSnakeUpper(),
        x.ReporterActorId,
        x.Title,
        x.Description,
        x.EnvironmentLabel,
        x.ResolutionNotes,
        x.ReviewedBy,
        x.ReviewedAt,
        x.CreatedAt,
        x.UpdatedAt);
}
