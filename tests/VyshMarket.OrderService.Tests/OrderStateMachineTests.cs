using VyshMarket.Contracts;
using VyshMarket.OrderService.Orders;

namespace VyshMarket.OrderService.Tests;

public class OrderStateMachineTests
{
    [Fact]
    public void ApplyPaymentResult_AwaitingPayment_Success_MovesToPaid()
    {
        var next = OrderStateMachine.ApplyPaymentResult(
            OrderStatus.AwaitingPayment,
            new PaymentResultEvent { OrderId = Guid.NewGuid(), Succeeded = true });

        Assert.Equal(OrderStatus.Paid, next);
    }

    [Fact]
    public void ApplyPaymentResult_AwaitingPayment_Failure_MovesToPaymentFailed()
    {
        var next = OrderStateMachine.ApplyPaymentResult(
            OrderStatus.AwaitingPayment,
            new PaymentResultEvent
            {
                OrderId = Guid.NewGuid(),
                Succeeded = false,
                FailureReason = "Payment declined by issuer.",
            });

        Assert.Equal(OrderStatus.PaymentFailed, next);
    }

    [Theory]
    [InlineData(OrderStatus.New)]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.PaymentFailed)]
    public void ApplyPaymentResult_NotAwaitingPayment_StatusUnchanged(OrderStatus status)
    {
        var next = OrderStateMachine.ApplyPaymentResult(
            status,
            new PaymentResultEvent { OrderId = Guid.NewGuid(), Succeeded = true });

        Assert.Equal(status, next);
    }
}