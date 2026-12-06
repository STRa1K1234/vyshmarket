using Dapper;
using Npgsql;
using VyshMarket.Contracts;

namespace VyshMarket.OrderService.Orders;

/// <summary>Репозиторий заказов (PostgreSQL + Dapper).</summary>
public sealed class OrderRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public OrderRepository(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<Order>(
            "SELECT id, user_id, customer_name, total_amount, status, created_at FROM orders WHERE id = @id",
            new { id });
    }

    public async Task<IReadOnlyList<Order>> GetAllAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<Order>(
            "SELECT id, user_id, customer_name, total_amount, status, created_at FROM orders ORDER BY created_at DESC LIMIT @limit",
            new { limit });
        return rows.AsList();
    }

    public async Task InsertAsync(Order order, OrderCreatedEvent orderCreated, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(
            "INSERT INTO orders (id, user_id, customer_name, total_amount, status, created_at) " +
            "VALUES (@Id, @UserId, @CustomerName, @TotalAmount, @Status, @CreatedAt)",
            new
            {
                order.Id,
                order.UserId,
                order.CustomerName,
                order.TotalAmount,
                Status = (int)order.Status,
                order.CreatedAt,
            },
            transaction);

        // Transactional Outbox: событие публикуется отдельным диспетчером
        // после успешной фиксации заказа в БД.
        await connection.ExecuteAsync(
            "INSERT INTO order_outbox (id, order_id, payload, created_at, published_at) " +
            "VALUES (@Id, @OrderId, @Payload, @CreatedAt, NULL)",
            new
            {
                Id = Guid.NewGuid(),
                OrderId = order.Id,
                Payload = System.Text.Json.JsonSerializer.Serialize(orderCreated, EventJsonOptions.Value),
                CreatedAt = DateTimeOffset.UtcNow,
            },
            transaction);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Неотправленные события outbox (для диспетчера).</summary>
    public async Task<IReadOnlyList<OutboxRow>> GetUnpublishedOutboxAsync(int limit, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<OutboxRow>(
            "SELECT id, order_id, payload FROM order_outbox WHERE published_at IS NULL ORDER BY created_at LIMIT @limit",
            new { limit });
        return rows.AsList();
    }

    public async Task MarkOutboxPublishedAsync(Guid outboxId, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            "UPDATE order_outbox SET published_at = @publishedAt WHERE id = @id",
            new { id = outboxId, publishedAt = DateTimeOffset.UtcNow });
    }

    public async Task UpdateStatusAsync(Guid id, OrderStatus status, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            "UPDATE orders SET status = @status WHERE id = @id",
            new { id, status = (int)status });
    }
}

/// <summary>Строка outbox для диспетчера.</summary>
public sealed record OutboxRow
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