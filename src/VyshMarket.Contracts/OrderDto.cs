namespace VyshMarket.Contracts;

/// <summary>DTO заказа, возвращаемый API.</summary>
public sealed record OrderDto
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public decimal TotalAmount { get; init; }

    public OrderStatus Status { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}