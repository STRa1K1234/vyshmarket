using VyshMarket.Contracts;

namespace VyshMarket.OrderService.Orders;

/// <summary>Переходы статусов заказа под влиянием результата оплаты (чистая логика).</summary>
public static class OrderStateMachine
{
    /// <summary>
    /// Применяет результат оплаты к текущему статусу.
    /// Изменения возможны только из статуса <see cref="OrderStatus.AwaitingPayment"/>.
    /// </summary>
    public static OrderStatus ApplyPaymentResult(OrderStatus current, PaymentResultEvent result)
    {
        if (current != OrderStatus.AwaitingPayment)
        {
            return current;
        }

        return result.Succeeded ? OrderStatus.Paid : OrderStatus.PaymentFailed;
    }
}