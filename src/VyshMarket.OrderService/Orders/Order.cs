using VyshMarket.Contracts;

namespace VyshMarket.OrderService.Orders;

/// <summary>Доменная сущность заказа.</summary>
public sealed class Order
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public decimal TotalAmount { get; init; }

    public OrderStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
}