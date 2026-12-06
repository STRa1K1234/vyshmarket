using VyshMarket.Contracts;

namespace VyshMarket.OrderService.Orders;

/// <summary>Правила валидации и расчёта заказа (чистая логика, покрыта тестами).</summary>
public static class OrderRules
{
    /// <summary>Проверяет запрос на создание заказа.</summary>
    /// <param name="request">Запрос.</param>
    /// <param name="error">Текст ошибки (null, если валидно).</param>
    /// <returns>true, если заказ можно создать.</returns>
    public static bool Validate(CreateOrderRequest request, out string? error)
    {
        error = null;

        if (request.UserId == Guid.Empty)
        {
            error = "UserId is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.CustomerName))
        {
            error = "CustomerName is required.";
            return false;
        }

        if (request.Items.Count == 0)
        {
            error = "At least one item is required.";
            return false;
        }

        foreach (var item in request.Items)
        {
            if (string.IsNullOrWhiteSpace(item.ProductName))
            {
                error = "ProductName is required.";
                return false;
            }

            if (item.Quantity <= 0)
            {
                error = "Quantity must be positive.";
                return false;
            }

            if (item.UnitPrice <= 0)
            {
                error = "UnitPrice must be positive.";
                return false;
            }
        }

        return true;
    }

    /// <summary>Суммарная стоимость заказа.</summary>
    public static decimal CalculateTotal(CreateOrderRequest request) =>
        request.Items.Sum(item => item.Quantity * item.UnitPrice);
}