namespace MHE.Application.DTOs;

public sealed record DatasetValidationFindingDto(
    string Severity,
    string Category,
    string Code,
    string EntityType,
    string EntityCode,
    string Message);

public sealed record FactoryDatasetValidationReportDto(
    Guid FactoryId,
    string FactoryCode,
    string FactoryName,
    bool IsPilot,
    DateTimeOffset GeneratedAtUtc,
    bool IsReadyForOperations,
    int ErrorsCount,
    int WarningsCount,
    int TotalLocations,
    int PickupLocations,
    int DropLocations,
    int TotalRoadNodes,
    int TotalRoadEdges,
    int OpenRoadEdges,
    int ConnectedComponentCount,
    int DisconnectedNodeCount,
    int ActiveMheTypes,
    int OperationalMheAssets,
    int QualifiedActiveDrivers,
    IReadOnlyList<DatasetValidationFindingDto> Findings);

public sealed record CreatePilotFeedbackRequestDto(
    string Category,
    string Severity,
    string Title,
    string Description,
    string? BookingReference = null);

public sealed record ReviewPilotFeedbackRequestDto(
    string Status,
    string? ResolutionNotes = null);

public sealed record PilotFeedbackDto(
    Guid Id,
    Guid FactoryId,
    Guid? BookingId,
    string? BookingReference,
    string Source,
    string Category,
    string Severity,
    string Status,
    string ReporterActorId,
    string Title,
    string Description,
    string EnvironmentLabel,
    string? ResolutionNotes,
    string? ReviewedBy,
    DateTimeOffset? ReviewedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);
