namespace VyshMarket.Contracts;

/// <summary>Жизненный цикл заказа в ВышМаркете.</summary>
public enum OrderStatus
{
    /// <summary>Создан, ещё не отправлен на оплату.</summary>
    New = 0,

    /// <summary>Отправлен в Payments Service, ждёт результата.</summary>
    AwaitingPayment = 1,

    /// <summary>Оплачен.</summary>
    Paid = 2,

    /// <summary>Оплата отклонена.</summary>
    PaymentFailed = 3,
}