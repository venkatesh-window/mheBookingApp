using MHE.Domain.Enums;
using MHE.Domain.StateMachine;

namespace MHE.UnitTests;

public sealed class BookingStateMachineTests
{
    [Fact]
    public void ValidateTransition_HappyPathWithAutoConfirm_Succeeds()
    {
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.Created, BookingStatus.SearchingForDriver, null, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.SearchingForDriver, BookingStatus.Accepted, null, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.Accepted, BookingStatus.EnRouteToPickup, null, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.EnRouteToPickup, BookingStatus.ArrivedAtPickup, null, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.ArrivedAtPickup, BookingStatus.OtpPending, null, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.OtpPending, BookingStatus.PickupVerified, null, false).IsSuccess);

        var verifiedAt = DateTimeOffset.UtcNow;
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.PickupVerified, BookingStatus.EnRouteToDestination, verifiedAt, false).IsSuccess);
        Assert.True(BookingStateMachine.ValidateTransition(BookingStatus.EnRouteToDestination, BookingStatus.Completed, verifiedAt, false).IsSuccess);
    }

    [Fact]
    public void ValidateTransition_CompletedBeforePickupVerified_Fails()
    {
        var result = BookingStateMachine.ValidateTransition(BookingStatus.EnRouteToDestination, BookingStatus.Completed, null, false);
        Assert.True(result.IsFailure);
        Assert.Equal("PICKUP_NOT_VERIFIED", result.Error.Code);
    }

    [Fact]
    public void ValidateTransition_InvalidJumpFromAcceptedToCompleted_Fails()
    {
        var result = BookingStateMachine.ValidateTransition(BookingStatus.Accepted, BookingStatus.Completed, DateTimeOffset.UtcNow, false);
        Assert.True(result.IsFailure);
        Assert.Equal("INVALID_STATE_TRANSITION", result.Error.Code);
    }

    [Fact]
    public void ValidateTransition_DirectCompletionWhenEmployeeConfirmationRequired_Fails()
    {
        var verifiedAt = DateTimeOffset.UtcNow;
        var direct = BookingStateMachine.ValidateTransition(BookingStatus.EnRouteToDestination, BookingStatus.Completed, verifiedAt, requireEmployeeDeliveryConfirmation: true);
        Assert.True(direct.IsFailure);
        Assert.Equal("EMPLOYEE_CONFIRMATION_REQUIRED", direct.Error.Code);

        var viaArrived = BookingStateMachine.ValidateTransition(BookingStatus.ArrivedAtDestination, BookingStatus.Completed, verifiedAt, requireEmployeeDeliveryConfirmation: true);
        Assert.True(viaArrived.IsSuccess);
    }

    [Fact]
    public void ValidateTransition_RetryFromDriverNotFound_Succeeds()
    {
        Assert.True(BookingStateMachine.CanTransition(BookingStatus.DriverNotFound, BookingStatus.SearchingForDriver));
    }
}
