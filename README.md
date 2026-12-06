# ВышМаркет — ДЗ-4

Микросервисная система интернет-магазина «ВышМаркет»: заказы, оплата и асинхронная интеграция через NATS JetStream.

## Архитектура

```
                ┌─────────────────────┐
   клиент ───▶  │  Gateway (YARP)     │  :5000
                │  /api/orders → Order│
                │  /api/payments → Pay│
                └─────────┬───────────┘
                          │
          ┌───────────────┴────────────────┐
          ▼                                ▼
 ┌─────────────────┐            ┌──────────────────┐
 │  Order Service  │            │ Payments Service │
 │       :5001     │            │      :5002       │
 └───────┬─────────┘            └────────┬─────────┘
         │  orders.created (outbox)      │
         ├──────────────────────────────▶│
         │                               │
         │   payments.result (outbox)    │
         ◀───────────────────────────────┤
         │                               │
    PostgreSQL                       PostgreSQL
  (vyshmarket_orders)           (vyshmarket_payments)
```

- **Gateway** — YARP reverse proxy, только маршрутизация (`/api/orders/*` → Order Service, `/api/payments/*` → Payments Service).
- **Order Service** — приём и хранение заказов, статусная модель заказа.
- **Payments Service** — обработка платежей (имитация провайдера) и публикация результатов.
- **NATS JetStream** — брокер сообщений (стримы `ORDERS` и `PAYMENTS`, durable-консюмеры `order-service` и `payments-service`).
- **PostgreSQL** — по базе на сервис; доступ через Dapper + Npgsql.

## Жизненный цикл заказа

`New → AwaitingPayment → Paid | PaymentFailed`

Результат оплаты применяется к заказу только из состояния `AwaitingPayment` (см. `OrderStateMachine`).

## Надёжная доставка (интеграционные паттерны)

1. **Transactional Outbox** (оба сервиса): заказ/платёж и событие сохраняются в БД **одной транзакцией** в таблицу outbox (`order_outbox` / `payment_outbox`). Фоновый диспетчер (`OutboxDispatcher` / `PaymentOutboxDispatcher`) публикует события в JetStream и помечает их отправленными. Потеря события при падении сервиса исключена.
2. **Идемпотентный консюмер** (Payments Service): повторная доставка `orders.created` пропускается — проверка по `order_id` + уникальный индекс `payments.order_id`.

## Запуск

### Docker Compose (рекомендуется)

```bash
docker compose up --build
```

| Сервис | URL |
|---|---|
| Gateway | http://localhost:5000 |
| Order Service (Swagger) | http://localhost:5001/swagger |
| Payments Service (Swagger) | http://localhost:5002/swagger |
| PostgreSQL | localhost:5432 (postgres/postgres) |
| NATS | localhost:4222 (мониторинг :8222) |

### Локально (dotnet run)

Нужны запущенные PostgreSQL и NATS (`docker compose up postgres nats -d`), затем:

```bash
dotnet run --project src/VyshMarket.OrderService
dotnet run --project src/VyshMarket.PaymentsService
dotnet run --project src/VyshMarket.Gateway
```

## Примеры запросов

```bash
# создать заказ через gateway
curl -X POST http://localhost:5000/api/orders \
  -H "Content-Type: application/json" \
  -d '{"customerName":"Ivan","items":[{"productName":"Book","quantity":2,"unitPrice":100.5}]}'

# список заказов
curl http://localhost:5000/api/orders
```

Клиент с именем, содержащим `decline`, получает отказ оплаты — удобно проверять ветку `PaymentFailed`.

Готовая **Postman-коллекция**: `postman/vyshmarket.postman_collection.json`.

## Тесты

Юнит-тесты (xUnit) покрывают чистую доменную логику: валидация и расчёт суммы заказа, машина состояний, правила оплаты.

```bash
dotnet test
```

23 теста: 17 — Order Service, 6 — Payments Service.

## Структура репозитория

```
src/
  VyshMarket.Contracts/          # общие DTO и события, имена стримов/сабджектов
  VyshMarket.Gateway/            # YARP reverse proxy
  VyshMarket.OrderService/       # заказы + outbox + консюмер результатов оплат
  VyshMarket.PaymentsService/    # платежи + outbox + консюмер заказов
tests/
  VyshMarket.OrderService.Tests/
  VyshMarket.PaymentsService.Tests/
postman/                         # Postman-коллекция
docker-compose.yml
```

---

*Примечание: ИИ использован для тестов и написания файла README.*