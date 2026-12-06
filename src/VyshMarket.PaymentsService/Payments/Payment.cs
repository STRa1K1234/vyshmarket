namespace VyshMarket.PaymentsService.Payments;

/// <summary>Доменная сущность платежа.</summary>
public sealed class Payment
{
    public Guid Id { get; init; }

    public Guid OrderId { get; init; }

    public decimal Amount { get; init; }

    public bool Succeeded { get; init; }

    public string? FailureReason { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}