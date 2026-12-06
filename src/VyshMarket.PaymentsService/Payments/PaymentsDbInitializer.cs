using Dapper;
using Npgsql;

namespace VyshMarket.PaymentsService.Payments;

/// <summary>Создание схемы БД при старте сервиса.</summary>
public static class PaymentsDbInitializer
{
    public static async Task InitializeAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            """
            CREATE TABLE IF NOT EXISTS payments (
                id UUID PRIMARY KEY,
                order_id UUID NOT NULL UNIQUE,
                amount NUMERIC(18,2) NOT NULL,
                succeeded BOOLEAN NOT NULL,
                failure_reason TEXT,
                processed_at TIMESTAMPTZ NOT NULL
            );
            CREATE TABLE IF NOT EXISTS payment_outbox (
                id UUID PRIMARY KEY,
                order_id UUID NOT NULL,
                payload TEXT NOT NULL,
                created_at TIMESTAMPTZ NOT NULL,
                published_at TIMESTAMPTZ
            );
            CREATE INDEX IF NOT EXISTS ix_payment_outbox_unpublished
                ON payment_outbox (created_at) WHERE published_at IS NULL;
            """);
    }
}