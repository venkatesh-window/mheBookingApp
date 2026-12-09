using MHE.Domain.Common;
using MHE.Domain.Enums;

namespace MHE.Domain.StateMachine;

public static class BookingStateMachine
{
    private static readonly IReadOnlyDictionary<BookingStatus, BookingStatus[]> AllowedTransitions =
        new Dictionary<BookingStatus, BookingStatus[]>
        {
            [BookingStatus.Created] =
            [
                BookingStatus.SearchingForDriver,
                BookingStatus.Cancelled,
                BookingStatus.Expired
            ],
            [BookingStatus.SearchingForDriver] =
            [
                BookingStatus.Accepted,
                BookingStatus.DriverNotFound,
                BookingStatus.Cancelled,
                BookingStatus.Expired
            ],
            [BookingStatus.DriverNotFound] =
            [
                BookingStatus.SearchingForDriver,
                BookingStatus.Cancelled
            ],
            [BookingStatus.Accepted] =
            [
                BookingStatus.EnRouteToPickup,
                BookingStatus.ArrivedAtPickup,
                BookingStatus.Cancelled,
                BookingStatus.Failed
            ],
            [BookingStatus.EnRouteToPickup] =
            [
                BookingStatus.ArrivedAtPickup,
                BookingStatus.Cancelled,
                BookingStatus.Failed
            ],
            [BookingStatus.ArrivedAtPickup] =
            [
                BookingStatus.OtpPending,
                BookingStatus.Cancelled,
                BookingStatus.Failed
            ],
            [BookingStatus.OtpPending] =
            [
                BookingStatus.PickupVerified,
                BookingStatus.Cancelled,
                BookingStatus.Failed
            ],
            [BookingStatus.PickupVerified] =
            [
                BookingStatus.EnRouteToDestination,
                BookingStatus.Failed
            ],
            [BookingStatus.EnRouteToDestination] =
            [
                BookingStatus.ArrivedAtDestination,
                BookingStatus.Completed,
                BookingStatus.Failed
            ],
            [BookingStatus.ArrivedAtDestination] =
            [
                BookingStatus.Completed,
                BookingStatus.Failed
            ],
            [BookingStatus.Completed] = [],
            [BookingStatus.Cancelled] = [],
            [BookingStatus.Expired] = [],
            [BookingStatus.Failed] = []
        };

    public static readonly IReadOnlySet<BookingStatus> TerminalStatuses = new HashSet<BookingStatus>
    {
        BookingStatus.Completed,
        BookingStatus.Cancelled,
        BookingStatus.Expired,
        BookingStatus.Failed
    };

    public static readonly IReadOnlySet<BookingStatus> ActiveOccupyingStatuses = new HashSet<BookingStatus>
    {
        BookingStatus.Accepted,
        BookingStatus.EnRouteToPickup,
        BookingStatus.ArrivedAtPickup,
        BookingStatus.OtpPending,
        BookingStatus.PickupVerified,
        BookingStatus.EnRouteToDestination,
        BookingStatus.ArrivedAtDestination
    };

    public static readonly IReadOnlySet<BookingStatus> PrePickupCancellableStatuses = new HashSet<BookingStatus>
    {
        BookingStatus.Created,
        BookingStatus.SearchingForDriver,
        BookingStatus.DriverNotFound,
        BookingStatus.Accepted,
        BookingStatus.EnRouteToPickup,
        BookingStatus.ArrivedAtPickup,
        BookingStatus.OtpPending
    };

    public static bool CanTransition(BookingStatus from, BookingStatus to) =>
        AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);

    public static Result ValidateTransition(
        BookingStatus from,
        BookingStatus to,
        DateTimeOffset? pickupVerifiedAt,
        bool requireEmployeeDeliveryConfirmation)
    {
        if (!CanTransition(from, to))
        {
            return Result.Failure(new DomainError(
                "INVALID_STATE_TRANSITION",
                $"Booking cannot transition from '{from}' to '{to}'.",
                409));
        }

        if (to is BookingStatus.EnRouteToDestination or BookingStatus.ArrivedAtDestination or BookingStatus.Completed
            && pickupVerifiedAt is null)
        {
            return Result.Failure(new DomainError(
                "PICKUP_NOT_VERIFIED",
                "Delivery progression requires verified pickup OTP completion first.",
                409));
        }

        if (from == BookingStatus.EnRouteToDestination
            && to == BookingStatus.Completed
            && requireEmployeeDeliveryConfirmation)
        {
            return Result.Failure(new DomainError(
                "EMPLOYEE_CONFIRMATION_REQUIRED",
                "Factory policy requires arrival at destination and employee confirmation before completion.",
                409));
        }

        return Result.Success();
    }
}
