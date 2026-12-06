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
            CREATE TABLE IF NOT EXISTS accounts (
                id UUID PRIMARY KEY,
                user_id UUID NOT NULL UNIQUE,
                balance NUMERIC(18,2) NOT NULL CHECK (balance >= 0),
                created_at TIMESTAMPTZ NOT NULL,
                updated_at TIMESTAMPTZ NOT NULL
            );
            -- Transactional Inbox: дедупликация входящих сообщений.
            CREATE TABLE IF NOT EXISTS payment_inbox (
                id UUID PRIMARY KEY,
                consumer_name TEXT NOT NULL,
                dedup_key UUID NOT NULL,
                processed_at TIMESTAMPTZ NOT NULL,
                CONSTRAINT ux_payment_inbox_dedup UNIQUE (consumer_name, dedup_key)
            );
            CREATE TABLE IF NOT EXISTS payments (
                id UUID PRIMARY KEY,
                order_id UUID NOT NULL UNIQUE,
                user_id UUID NOT NULL,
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
            CREATE INDEX IF NOT EXISTS ix_payments_user_id
                ON payments (user_id, processed_at DESC);
            """);
    }
}