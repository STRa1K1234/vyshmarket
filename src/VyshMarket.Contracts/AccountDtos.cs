namespace VyshMarket.Contracts;

/// <summary>Запрос на создание счёта пользователя.</summary>
public sealed record CreateAccountRequest
{
    public Guid UserId { get; init; }

    /// <summary>Начальный баланс (неотрицательный; по умолчанию 0).</summary>
    public decimal InitialBalance { get; init; }
}

/// <summary>Запрос на пополнение счёта.</summary>
public sealed record DepositRequest
{
    public decimal Amount { get; init; }
}

/// <summary>DTO счёта пользователя.</summary>
public sealed record AccountDto
{
    public Guid UserId { get; init; }

    public decimal Balance { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}