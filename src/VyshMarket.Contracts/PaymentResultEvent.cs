namespace VyshMarket.Contracts;

/// <summary>Событие «результат оплаты» — публикуется в JetStream (payments.result).</summary>
public sealed record PaymentResultEvent
{
    public Guid OrderId { get; init; }

    public bool Succeeded { get; init; }

    /// <summary>Причина отказа (заполняется, если Succeeded == false).</summary>
    public string? FailureReason { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}