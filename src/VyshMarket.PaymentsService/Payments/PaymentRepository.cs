using Dapper;
using Npgsql;
using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService.Payments;

/// <summary>Репозиторий платежей (PostgreSQL + Dapper).</summary>
public sealed class PaymentRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PaymentRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    /// <summary>Идемпотентность: уже обработанный заказ (in-бд дедупликация).</summary>
    public async Task<bool> ExistsByOrderIdAsync(Guid orderId, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var count = await connection.ExecuteScalarAsync<long>(
            "SELECT COUNT(1) FROM payments WHERE order_id = @orderId",
            new { orderId });
        return count > 0;
    }

    /// <summary>
    /// Фиксирует платёж и событие результата одной транзакцией
    /// (Transactional Outbox для payments.result).
    /// </summary>
    public async Task InsertAsync(Payment payment, PaymentResultEvent result, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(
            "INSERT INTO payments (id, order_id, amount, succeeded, failure_reason, processed_at) " +
            "VALUES (@Id, @OrderId, @Amount, @Succeeded, @FailureReason, @ProcessedAt)",
            new
            {
                payment.Id,
                payment.OrderId,
                payment.Amount,
                payment.Succeeded,
                payment.FailureReason,
                payment.ProcessedAt,
            },
            transaction);

        await connection.ExecuteAsync(
            "INSERT INTO payment_outbox (id, order_id, payload, created_at, published_at) " +
            "VALUES (@Id, @OrderId, @Payload, @CreatedAt, NULL)",
            new
            {
                Id = Guid.NewGuid(),
                OrderId = result.OrderId,
                Payload = System.Text.Json.JsonSerializer.Serialize(result, EventJsonOptions.Value),
                CreatedAt = DateTimeOffset.UtcNow,
            },
            transaction);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Неотправленные события outbox (для диспетчера).</summary>
    public async Task<IReadOnlyList<PaymentOutboxRow>> GetUnpublishedOutboxAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<PaymentOutboxRow>(
            "SELECT id, order_id, payload FROM payment_outbox WHERE published_at IS NULL ORDER BY created_at LIMIT @limit",
            new { limit });
        return rows.AsList();
    }

    public async Task MarkOutboxPublishedAsync(Guid outboxId, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            "UPDATE payment_outbox SET published_at = @publishedAt WHERE id = @id",
            new { id = outboxId, publishedAt = DateTimeOffset.UtcNow });
    }
}

/// <summary>Строка outbox платежей для диспетчера.</summary>
public sealed record PaymentOutboxRow
{
    public Guid Id { get; init; }

    public Guid OrderId { get; init; }

    public string Payload { get; init; } = string.Empty;
}

/// <summary>Общие параметры JSON-сериализации событий.</summary>
public static class EventJsonOptions
{
    public static readonly System.Text.Json.JsonSerializerOptions Value =
        new(System.Text.Json.JsonSerializerDefaults.Web);
}