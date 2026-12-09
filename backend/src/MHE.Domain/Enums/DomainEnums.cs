using System.Text;

namespace MHE.Domain.Enums;

public static class EnumFormatExtensions
{
    public static string ToSnakeUpper(this Enum value)
    {
        var pascal = value.ToString();
        if (string.IsNullOrEmpty(pascal)) return string.Empty;
        var sb = new StringBuilder(pascal.Length + 6);
        for (var i = 0; i < pascal.Length; i++)
        {
            var ch = pascal[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(pascal[i - 1]))
                sb.Append('_');
            sb.Append(char.ToUpperInvariant(ch));
        }
        return sb.ToString();
    }

    public static bool TryParseSnake<TEnum>(string? raw, out TEnum parsed) where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var compact = raw.Trim().Replace("_", string.Empty, StringComparison.Ordinal)
                                .Replace("-", string.Empty, StringComparison.Ordinal);
        return Enum.TryParse(compact, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }
}

public enum ContextType
{
    UserPortal,
    DriverPortal,
    FactoryAdmin
}

public enum ActorType
{
    UserPortal,
    DriverPortal,
    FactoryAdmin,
    SystemWorker
}

public enum LocationType
{
    Dock,
    Bay,
    Staging,
    AssemblyLine,
    Warehouse,
    ChargingStation,
    Other
}

public enum RoadNodeType
{
    Intersection,
    Junction,
    StationEntry,
    Boundary,
    Checkpoint
}

public enum RoadType
{
    MainAisle,
    CrossAisle,
    OutdoorLane,
    DockApron,
    Ramp,
    RestrictedCorridor
}

public enum RoadStatus
{
    Open,
    Closed,
    Maintenance,
    Blocked
}

public enum MheOperationalStatus
{
    Operational,
    Maintenance,
    OutOfService,
    Retired
}

public enum MheAvailabilityStatus
{
    Available,
    Allocated,
    InUse,
    Unavailable
}

public enum DriverAvailabilityStatus
{
    Available,
    OnTrip,
    OnBreak,
    Offline
}

public enum BookingType
{
    Immediate,
    Scheduled
}

public enum BookingStatus
{
    Created,
    SearchingForDriver,
    DriverNotFound,
    Accepted,
    EnRouteToPickup,
    ArrivedAtPickup,
    OtpPending,
    PickupVerified,
    EnRouteToDestination,
    ArrivedAtDestination,
    Completed,
    Cancelled,
    Expired,
    Failed
}

public enum BookingLocationRole
{
    Pickup,
    Drop
}

public enum AssignmentStatus
{
    Active,
    Completed,
    Cancelled,
    Failed
}

public enum DriverNotificationResponseStatus
{
    Pending,
    Accepted,
    Rejected,
    Superseded,
    Expired
}

public enum TrackingSessionStatus
{
    Active,
    Paused,
    Closed
}

public enum RouteLegType
{
    LegToPickup,
    LegToDestination
}

public enum RouteOptimizationMode
{
    ShortestDistance,
    FastestTime
}

public enum VerificationStage
{
    Pickup,
    Delivery
}

public enum DelayReportSource
{
    User,
    Driver,
    System
}

public enum DelayReportCategory
{
    DriverLate,
    WrongRoute,
    NotMoving,
    RoadBlocked,
    DestinationInaccessible,
    EquipmentIssue,
    SafetyIssue,
    OtherDelay,
    Other
}

public enum RouteDeviationEventType
{
    OffRoute,
    UnexpectedStop,
    MovingAway
}

public enum ImportDatasetType
{
    Factories,
    FactoryLocations,
    FactoryRoadNodes,
    FactoryRoadEdges,
    MheTypes,
    MheAssets,
    Drivers,
    DriverFactoryAssignments,
    DriverQualifications
}

public enum ImportFormat
{
    Csv,
    Json
}

public enum ImportJobStatus
{
    PreviewCompleted,
    Succeeded,
    FailedValidation
}

public enum AdminRole
{
    SuperAdmin,
    FactoryAdmin,
    DispatchOperator,
    FleetManager,
    ReadOnlyAuditor
}

public enum OperationalAlertType
{
    RouteDeviation,
    TripDelay,
    GpsStale,
    LowMatchConfidence,
    NoDriverFound,
    OtpLockout,
    RoadBlocked,
    SystemError,
    MaintenanceBlock,
    IntegrationFailure
}

public enum AlertSeverity
{
    Info,
    Warning,
    Critical
}

public enum AlertStatus
{
    Open,
    Acknowledged,
    InProgress,
    Resolved
}

public enum PilotFeedbackCategory
{
    BookingFailure,
    LocationIncorrect,
    GpsAccuracy,
    RouteIssue,
    DispatchDelay,
    DriverUsability,
    EmployeeUsability,
    MheAvailability,
    Other
}

public enum PilotFeedbackSource
{
    UserPortal,
    DriverPortal,
    AdminPortal
}

public enum PilotFeedbackStatus
{
    Open,
    InReview,
    Resolved,
    WontFix
}

public enum EnterpriseProviderMode
{
    Disabled,
    HttpRest,
    SandboxMock
}

public enum IntegrationDomain
{
    EmployeeDirectory,
    DriverRoster,
    MheInventory,
    Maintenance,
    Notifications,
    Identity
}

public enum IntegrationSyncMode
{
    Full,
    Incremental,
    EventDriven
}

public enum IntegrationSyncStatus
{
    Succeeded,
    PartialFailure,
    Failed,
    SkippedDisabled
}

public enum DeadLetterStatus
{
    PendingRetry,
    RetriedSucceeded,
    Exhausted,
    Dismissed
}

public enum NotificationChannelType
{
    InApp,
    Email,
    Sms,
    EnterpriseWebhook
}
