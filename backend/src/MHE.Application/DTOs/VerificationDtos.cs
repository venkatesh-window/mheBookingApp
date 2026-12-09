namespace MHE.Application.DTOs;

public sealed record StartPickupRouteRequestDto(
    double? Latitude = null,
    double? Longitude = null,
    double? AccuracyMeters = null,
    DateTimeOffset? ClientTimestampUtc = null);

public sealed record DriverArrivalRequestDto(
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    DateTimeOffset ClientTimestampUtc,
    Guid? MheAssetId = null,
    Guid? PointId = null);

public sealed record ArriveAtPickupResponseDto(
    Guid BookingId,
    string Status,
    double DistanceToPickupMeters,
    DateTimeOffset ArrivedAtPickupAtUtc,
    DateTimeOffset OtpExpiresAtUtc,
    DateTimeOffset OtpResendAvailableAtUtc,
    int AttemptsRemaining,
    int MaxAttempts);

public sealed record UserPickupOtpResponseDto(
    Guid BookingId,
    string BookingStatus,
    bool OtpAvailable,
    string? OtpCode,
    Guid? OtpId,
    DateTimeOffset? ExpiresAtUtc,
    int RemainingSeconds,
    int ResendCooldownRemainingSeconds,
    bool CanResend,
    int AttemptsUsed,
    int MaxAttempts,
    bool IsLocked,
    DateTimeOffset? LockedUntilUtc);

public sealed record VerifyPickupOtpRequestDto(
    string OtpCode,
    double? Latitude = null,
    double? Longitude = null,
    double? AccuracyMeters = null,
    DateTimeOffset? ClientTimestampUtc = null);

public sealed record VerifyPickupOtpResponseDto(
    Guid BookingId,
    string Status,
    DateTimeOffset PickupVerifiedAtUtc,
    RouteDetailsDto? DestinationRoute,
    string RouteState);

public sealed record ArriveAtDestinationResponseDto(
    Guid BookingId,
    string Status,
    double DistanceToDropMeters,
    DateTimeOffset ArrivedAtDestinationAtUtc,
    bool RequireEmployeeDeliveryConfirmation);

public sealed record CompleteDeliveryRequestDto(
    double Latitude,
    double Longitude,
    double AccuracyMeters,
    DateTimeOffset ClientTimestampUtc,
    Guid? MheAssetId = null,
    string? CompletionNotes = null);

public sealed record ConfirmDeliveryRequestDto(string? ConfirmationNotes = null);

public sealed record DeliveryCompletionResponseDto(
    Guid BookingId,
    string Status,
    bool AwaitingEmployeeConfirmation,
    DateTimeOffset? ArrivedAtDestinationAtUtc,
    DateTimeOffset? DriverSubmittedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    string? ConfirmedByActor,
    double? DistanceToDropMeters);

public sealed record PickupOtpGeneratedEventDto(
    Guid BookingId,
    Guid OtpId,
    string OtpCode,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset ResendAvailableAtUtc,
    int TtlSeconds,
    int ResendCooldownSeconds,
    int GenerationSequence);

public sealed record PickupVerificationStatusChangedDto(
    Guid BookingId,
    string BookingStatus,
    bool OtpPending,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? ResendAvailableAtUtc,
    int AttemptsUsed,
    int AttemptsRemaining,
    int MaxAttempts,
    bool IsLocked,
    DateTimeOffset? LockedUntilUtc,
    DateTimeOffset? PickupVerifiedAtUtc,
    DateTimeOffset OccurredAtUtc);

public sealed record PickupVerifiedEventDto(
    Guid BookingId,
    Guid DriverId,
    DateTimeOffset PickupVerifiedAtUtc,
    string Status);

public sealed record DeliveryCompletionPendingEventDto(
    Guid BookingId,
    Guid DriverId,
    DateTimeOffset ArrivedAtDestinationAtUtc,
    DateTimeOffset DriverSubmittedAtUtc,
    string Message);

public sealed record DeliveryCompletedEventDto(
    Guid BookingId,
    Guid DriverId,
    string ConfirmedByActor,
    DateTimeOffset CompletedAtUtc);
