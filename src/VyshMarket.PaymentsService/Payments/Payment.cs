namespace VyshMarket.PaymentsService.Payments;

/// <summary>Доменная сущность платежа (списание с счёта пользователя).</summary>
public sealed class Payment
{
    public Guid Id { get; init; }

    public Guid OrderId { get; init; }

    public Guid UserId { get; init; }

    public decimal Amount { get; init; }

    public bool Succeeded { get; init; }

    public string? FailureReason { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}