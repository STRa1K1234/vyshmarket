using Dapper;
using Npgsql;

namespace VyshMarket.PaymentsService.Payments;

/// <summary>Репозиторий счетов пользователей (PostgreSQL + Dapper).</summary>
public sealed class AccountRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public AccountRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<Account?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<Account>(
            "SELECT id, user_id, balance, created_at, updated_at FROM accounts WHERE user_id = @userId",
            new { userId });
    }

    /// <summary>Идемпотентное создание счёта: повторный вызов возвращает существующий.</summary>
    public async Task<(Account Account, bool Created)> CreateAsync(
        Guid userId,
        decimal initialBalance,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var inserted = await connection.ExecuteAsync(
            "INSERT INTO accounts (id, user_id, balance, created_at, updated_at) " +
            "VALUES (@Id, @UserId, @Balance, @CreatedAt, @UpdatedAt) ON CONFLICT (user_id) DO NOTHING",
            new
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Balance = initialBalance,
                CreatedAt = now,
                UpdatedAt = now,
            });

        var account = (await GetByUserIdAsync(userId, cancellationToken))!;
        return (account, inserted == 1);
    }

    /// <summary>Пополнение счёта: атомарный инкремент баланса на стороне БД.</summary>
    public async Task<bool> DepositAsync(Guid userId, decimal amount, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.ExecuteAsync(
            "UPDATE accounts SET balance = balance + @amount, updated_at = @now WHERE user_id = @userId",
            new { userId, amount, now = DateTimeOffset.UtcNow });
        return rows == 1;
    }

    /// <summary>История платежей пользователя (новые сверху).</summary>
    public async Task<IReadOnlyList<Payment>> GetPaymentsByUserIdAsync(
        Guid userId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<Payment>(
            "SELECT id, order_id, user_id, amount, succeeded, failure_reason, processed_at " +
            "FROM payments WHERE user_id = @userId ORDER BY processed_at DESC LIMIT @limit",
            new { userId, limit });
        return rows.AsList();
    }
}