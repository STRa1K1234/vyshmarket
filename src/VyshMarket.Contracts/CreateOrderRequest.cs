namespace VyshMarket.Contracts;

/// <summary>Запрос на создание заказа.</summary>
public sealed record CreateOrderRequest
{
    /// <summary>Идентификатор пользователя (обязателен).</summary>
    public Guid UserId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public IReadOnlyList<CreateOrderItem> Items { get; init; } = Array.Empty<CreateOrderItem>();
}

/// <summary>Позиция заказа.</summary>
public sealed record CreateOrderItem
{
    public string ProductName { get; init; } = string.Empty;

    public int Quantity { get; init; }

    public decimal UnitPrice { get; init; }
}