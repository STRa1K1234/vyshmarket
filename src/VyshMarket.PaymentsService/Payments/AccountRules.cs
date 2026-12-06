namespace VyshMarket.PaymentsService.Payments;

/// <summary>Чистая логика правил счетов (покрыта тестами).</summary>
public static class AccountRules
{
    /// <summary>Начальный баланс счёта не может быть отрицательным.</summary>
    public static bool ValidateInitialBalance(decimal initialBalance, out string? error)
    {
        if (initialBalance < 0)
        {
            error = "InitialBalance must be non-negative.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Сумма пополнения должна быть строго положительной.</summary>
    public static bool ValidateDepositAmount(decimal amount, out string? error)
    {
        if (amount <= 0)
        {
            error = "Deposit amount must be positive.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// CAS-условие списания: сумма положительна и баланса хватает.
    /// Применяется атомарным conditional UPDATE в БД (см. PaymentRepository).
    /// </summary>
    public static bool CanDebit(decimal balance, decimal amount) => amount > 0 && balance >= amount;
}