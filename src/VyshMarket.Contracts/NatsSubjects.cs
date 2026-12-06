namespace VyshMarket.Contracts;

/// <summary>Имена стримов, сабджектов и durable-консюмеров NATS JetStream.</summary>
public static class NatsSubjects
{
    public const string OrdersStream = "ORDERS";
    public const string PaymentsStream = "PAYMENTS";

    public const string OrderCreatedSubject = "orders.created";
    public const string PaymentResultSubject = "payments.result";

    public const string OrderServiceConsumer = "order-service";
    public const string PaymentsServiceConsumer = "payments-service";
}