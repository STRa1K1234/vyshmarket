using Dapper;
using Npgsql;
using VyshMarket.Contracts;

namespace VyshMarket.PaymentsService.Payments;

/// <summary>Репозиторий платежей (PostgreSQL + Dapper).</summary>
public sealed class PaymentRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PaymentRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    /// <summary>
    /// Обрабатывает orders.created ОДНОЙ транзакцией:
    /// 1. Transactional Inbox — дедупликация по ключу заказа (дубликат пропускается);
    /// 2. CAS-списание баланса — атомарный conditional UPDATE (параллельные
    ///    операции над балансом не ломают учёт: строка блокируется до commit);
    /// 3. запись платежа;
    /// 4. Transactional Outbox — событие результата фиксируется той же транзакцией.
    /// Возвращает null, если сообщение уже было обработано ранее.
    /// </summary>
    public async Task<PaymentResultEvent?> ProcessOrderCreatedAsync(
        OrderCreatedEvent created,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;

        // 1. Inbox: фиксируем сообщение; если ключ уже есть — дубликат.
        var inboxInserted = await connection.ExecuteAsync(
            "INSERT INTO payment_inbox (id, consumer_name, dedup_key, processed_at) " +
            "VALUES (@Id, @ConsumerName, @DedupKey, @ProcessedAt) ON CONFLICT DO NOTHING",
            new
            {
                Id = Guid.NewGuid(),
                ConsumerName = NatsSubjects.PaymentsServiceConsumer,
                DedupKey = created.OrderId,
                ProcessedAt = now,
            },
            transaction);

        if (inboxInserted == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        // 2. Решение платёжного провайдера (имитация).
        var (issuerSucceeded, issuerReason) = PaymentRules.Process(created.TotalAmount, created.CustomerName);

        bool succeeded;
        string? failureReason;
        if (!issuerSucceeded)
        {
            succeeded = false;
            failureReason = issuerReason;
        }
        else
        {
            // 3. CAS-списание: атомарный UPDATE с проверкой баланса в условии.
            //    0 обновлённых строк => счёта нет или средств не хватает.
            var debited = await connection.ExecuteAsync(
                "UPDATE accounts SET balance = balance - @amount, updated_at = @now " +
                "WHERE user_id = @userId AND balance >= @amount",
                new { userId = created.UserId, amount = created.TotalAmount, now },
                transaction);

            succeeded = debited == 1;
            failureReason = succeeded ? null : "Insufficient funds or account not found.";
        }

        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            OrderId = created.OrderId,
            UserId = created.UserId,
            Amount = created.TotalAmount,
            Succeeded = succeeded,
            FailureReason = failureReason,
            ProcessedAt = now,
        };

        await connection.ExecuteAsync(
            "INSERT INTO payments (id, order_id, user_id, amount, succeeded, failure_reason, processed_at) " +
            "VALUES (@Id, @OrderId, @UserId, @Amount, @Succeeded, @FailureReason, @ProcessedAt)",
            new
            {
                payment.Id,
                payment.OrderId,
                payment.UserId,
                payment.Amount,
                payment.Succeeded,
                payment.FailureReason,
                payment.ProcessedAt,
            },
            transaction);

        // 4. Outbox: результат оплаты публикуется диспетчером после commit.
        var result = new PaymentResultEvent
        {
            OrderId = created.OrderId,
            Succeeded = succeeded,
            FailureReason = failureReason,
            ProcessedAt = now,
        };

        await connection.ExecuteAsync(
            "INSERT INTO payment_outbox (id, order_id, payload, created_at, published_at) " +
            "VALUES (@Id, @OrderId, @Payload, @CreatedAt, NULL)",
            new
            {
                Id = Guid.NewGuid(),
                OrderId = result.OrderId,
                Payload = System.Text.Json.JsonSerializer.Serialize(result, EventJsonOptions.Value),
                CreatedAt = now,
            },
            transaction);

        await transaction.CommitAsync(cancellationToken);
        return result;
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