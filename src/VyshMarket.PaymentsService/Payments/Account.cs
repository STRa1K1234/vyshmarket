namespace VyshMarket.PaymentsService.Payments;

/// <summary>Счёт пользователя в ВышМаркете.</summary>
public sealed class Account
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public decimal Balance { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}