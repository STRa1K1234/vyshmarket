using Dapper;
using Npgsql;

namespace VyshMarket.OrderService.Orders;

/// <summary>Создание схемы БД при старте сервиса.</summary>
public static class DbInitializer
{
    private const int MaxAttempts = 15;

    /// <summary>Создаёт таблицы; повторяет попытку, пока PostgreSQL не станет доступен.</summary>
    public static async Task InitializeAsync(
        NpgsqlDataSource dataSource,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CreateSchemaAsync(dataSource, cancellationToken);
                return;
            }
            catch (NpgsqlException ex) when (attempt < MaxAttempts)
            {
                logger.LogWarning(ex, "Database is not ready (attempt {Attempt}); retrying in 2 seconds", attempt);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    private static async Task CreateSchemaAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS orders (
                id UUID PRIMARY KEY,
                user_id UUID NOT NULL,
                customer_name TEXT NOT NULL,
                total_amount NUMERIC(18,2) NOT NULL,
                status INTEGER NOT NULL,
                created_at TIMESTAMPTZ NOT NULL
            );
            CREATE TABLE IF NOT EXISTS order_outbox (
                id UUID PRIMARY KEY,
                order_id UUID NOT NULL,
                payload TEXT NOT NULL,
                created_at TIMESTAMPTZ NOT NULL,
                published_at TIMESTAMPTZ
            );
            CREATE INDEX IF NOT EXISTS ix_order_outbox_unpublished
                ON order_outbox (created_at) WHERE published_at IS NULL;
            """);
    }
}