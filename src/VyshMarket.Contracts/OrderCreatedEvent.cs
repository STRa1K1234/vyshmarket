namespace VyshMarket.Contracts;

/// <summary>Событие «заказ создан» — публикуется в JetStream (orders.created).</summary>
public sealed record OrderCreatedEvent
{
    public Guid OrderId { get; init; }

    /// <summary>Идентификатор пользователя — с его счёта списываются деньги.</summary>
    public Guid UserId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    public decimal TotalAmount { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}