namespace VyshMarket.PaymentsService.Payments;

/// <summary>
/// Имитация платёжного провайдера: детерминированные правила решения
/// (чистая логика, покрыта тестами).
/// </summary>
public static class PaymentRules
{
    /// <summary>
    /// Определяет результат оплаты.
    /// Правила: сумма должна быть положительной; имя клиента,
    /// содержащее подстроку "decline" (без учёта регистра), приводит к отказу.
    /// </summary>
    /// <param name="amount">Сумма платежа.</param>
    /// <param name="customerName">Имя клиента.</param>
    /// <returns>Успех и, при отказе, причина.</returns>
    public static (bool Succeeded, string? FailureReason) Process(decimal amount, string customerName)
    {
        if (amount <= 0)
        {
            return (false, "Amount must be positive.");
        }

        if (customerName.Contains("decline", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Payment declined by issuer.");
        }

        return (true, null);
    }
}