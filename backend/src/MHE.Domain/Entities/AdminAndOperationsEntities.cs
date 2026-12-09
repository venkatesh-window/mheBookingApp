using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.Entities;

public sealed class OperationalAlert : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid? BookingId { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? MheAssetId { get; set; }
    public Guid? EdgeId { get; set; }
    public OperationalAlertType AlertType { get; set; }
    public AlertSeverity Severity { get; set; }
    public AlertStatus Status { get; set; } = AlertStatus.Open;
    public string DeduplicationKey { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public int OccurrenceCount { get; set; } = 1;
    public string? AcknowledgedBy { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public string? AssignedOperator { get; set; }
    public DateTimeOffset? AssignedAt { get; set; }
    public string? ResolutionNotes { get; set; }
    public string? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public DateTimeOffset FirstOccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastOccurredAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public Booking? Booking { get; set; }
    public Driver? Driver { get; set; }
}

public sealed class PilotFeedback : EntityBase, IFactoryOwnedEntity
{
    public Guid FactoryId { get; set; }
    public Guid? BookingId { get; set; }
    public string? BookingReference { get; set; }
    public PilotFeedbackSource Source { get; set; }
    public PilotFeedbackCategory Category { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Warning;
    public PilotFeedbackStatus Status { get; set; } = PilotFeedbackStatus.Open;
    public string ReporterActorId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string EnvironmentLabel { get; set; } = "Pilot";
    public string? ResolutionNotes { get; set; }
    public string? ReviewedBy { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Factory Factory { get; set; } = null!;
    public Booking? Booking { get; set; }
}
