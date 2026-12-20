# ВышМаркет — ДЗ-4

Микросервисная система интернет-магазина «ВышМаркет»: счета пользователей, заказы, оплата и асинхронная интеграция через NATS JetStream.

## Архитектура

```
                ┌─────────────────────┐
   клиент ───▶  │  Gateway (YARP)     │  :5000
                │  /api/orders → Order│
                │  /api/accounts→Pay  │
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

- **Gateway** — YARP reverse proxy, только маршрутизация (`/api/orders/*` → Order Service, `/api/accounts/*` → Payments Service).
- **Order Service** — приём и хранение заказов (`user_id` обязателен), статусная модель заказа.
- **Payments Service** — счета пользователей (создание, пополнение, баланс, история платежей), асинхронное списание денег по событию `orders.created`.
- **NATS JetStream** — брокер сообщений (стримы `ORDERS` и `PAYMENTS`, durable-консюмеры `order-service` и `payments-service`), доставка at-least-once.
- **PostgreSQL** — по базе на сервис; доступ через Dapper + Npgsql.

## Счета пользователей (Payments Service)

| Метод | Путь | Назначение |
|---|---|---|
| POST | `/accounts` | создать счёт (`userId`, `initialBalance` ≥ 0; идемпотентно) |
| GET | `/accounts/{userId}` | баланс счёта |
| POST | `/accounts/{userId}/deposits` | пополнение счёта (`amount` > 0) |
| GET | `/accounts/{userId}/payments` | история платежей |

## Заказы (Order Service)

| Метод | Путь | Назначение |
|---|---|---|
| POST | `/orders` | создать заказ (`userId`, `customerName`, `items`); оплата запускается асинхронно |
| GET | `/orders?userId={userId}` | список заказов пользователя (`userId` обязателен) |
| GET | `/orders/{orderId}?userId={userId}` | статус заказа (`userId` необязателен; чужой заказ → 404) |

Через Gateway те же пути доступны с префиксом `/api` (`/api/orders`, `/api/accounts`). `user_id` по условию приходит в каждом запросе: в теле при создании, в пути или параметре `userId` при чтении.

## Сценарий создания заказа (асинхронный)

1. Клиент → Gateway → Order Service: `POST /api/orders`.
2. Order Service **одной транзакцией** сохраняет заказ в статусе `AwaitingPayment` и событие `OrderCreated` в `order_outbox`, сразу отвечает `201 Created`.
3. `OutboxDispatcher` публикует событие в JetStream (`orders.created`, `Nats-Msg-Id` = id строки outbox) и только после подтверждения (PubAck) помечает строку отправленной.
4. Payments Service (durable-консюмер, явный ack) **одной транзакцией**: запись в `payment_inbox` → CAS-списание → запись в `payments` → событие `PaymentResult` в `payment_outbox`. Ack в JetStream — только после commit.
5. `PaymentOutboxDispatcher` публикует `payments.result`.
6. Order Service условно переводит заказ `AwaitingPayment → Paid | PaymentFailed`.

Остальные сценарии (счета, баланс, список и статус заказов) синхронные.

## Жизненный цикл заказа

`New → AwaitingPayment → Paid | PaymentFailed`

Результат оплаты применяется к заказу только из состояния `AwaitingPayment` (см. `OrderStateMachine`) условным `UPDATE ... WHERE status = AwaitingPayment`, поэтому повторное `payments.result` ничего не меняет. Заказ создаётся сразу в `AwaitingPayment`: событие `orders.created` уходит в Payments Service асинхронно.

## Надёжная доставка и exactly-once списание (интеграционные паттерны)

1. **Transactional Outbox** (оба сервиса): заказ/платёж и событие сохраняются в БД **одной транзакцией** в таблицу outbox (`order_outbox` / `payment_outbox`). Фоновый диспетчер (`OutboxDispatcher` / `PaymentOutboxDispatcher`) публикует события в JetStream и помечает их отправленными. Потеря события при падении сервиса исключена.
2. **Transactional Inbox** (Payments Service): каждое входящее `orders.created` фиксируется в таблице `payment_inbox` (уникальный ключ `consumer_name + dedup_key = order_id`) **в той же транзакции**, что и списание. Повторная доставка того же события (at-least-once) пропускается — деньги списываются **effectively exactly-once**.
3. **CAS над балансом**: списание выполняется атомарным conditional-запросом
   `UPDATE accounts SET balance = balance - :amount WHERE user_id = :uid AND balance >= :amount`
   (PostgreSQL блокирует строку до конца транзакции). Параллельные операции над балансом не ломают учёт: либо списание проходит, либо получает «insufficient funds», отрицательных балансов нет (CHECK-ограничение). Пополнение — тоже атомарный инкремент `balance = balance + :amount`.
4. **At-least-once доставка**: стримы JetStream хранятся на диске, консюмеры durable с явным ack (`AckWait` 30 с, до 10 повторов). Сообщение подтверждается только после фиксации транзакции; при падении сервиса оно будет доставлено повторно, а Inbox / условный переход статуса делают повтор безопасным.
5. **Дедупликация на стороне брокера**: каждое событие публикуется с `Nats-Msg-Id` = id строки outbox, поэтому повторная публикация той же строки (сервис упал между publish и пометкой) отбрасывается JetStream в окне дедупликации.
6. **Отказоустойчивость при старте**: сервисы ждут PostgreSQL (повторные попытки создания схемы), диспетчеры и консюмеры переживают ошибки брокера/БД и продолжают с паузой.

## Сценарий проверки

1. `POST /api/accounts` — создать счёт пользователю `{{userId}}`.
2. `POST /api/accounts/{{userId}}/deposits` — пополнить (например, 10000).
3. `POST /api/orders` — создать заказ на сумму ≤ баланса.
4. `GET /api/orders/{{orderId}}?userId={{userId}}` — статус становится `Paid` (асинхронно, ~2–4 с).
5. `GET /api/accounts/{{userId}}` — баланс уменьшился на сумму заказа.
6. Ветки отказа: заказ без счёта / с суммой больше баланса → `PaymentFailed` («Insufficient funds or account not found»); имя клиента, содержащее `decline`, → отказ эмитента («Payment declined by issuer»).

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
# создать счёт и пополнить его
curl -X POST http://localhost:5000/api/accounts \
  -H "Content-Type: application/json" \
  -d '{"userId":"11111111-1111-1111-1111-111111111111","initialBalance":0}'
curl -X POST http://localhost:5000/api/accounts/11111111-1111-1111-1111-111111111111/deposits \
  -H "Content-Type: application/json" \
  -d '{"amount":10000}'

# проверить баланс
curl http://localhost:5000/api/accounts/11111111-1111-1111-1111-111111111111

# создать заказ через gateway (user_id обязателен)
curl -X POST http://localhost:5000/api/orders \
  -H "Content-Type: application/json" \
  -d '{"userId":"11111111-1111-1111-1111-111111111111","customerName":"Ivan","items":[{"productName":"Book","quantity":2,"unitPrice":100.5}]}'

# список заказов пользователя
curl "http://localhost:5000/api/orders?userId=11111111-1111-1111-1111-111111111111"
```

### Сквозная проверка

После `docker compose up --build` скрипт проверяет успешную оплату, отказы, 10 параллельных заказов (CAS: оплачено ровно столько, на сколько хватает баланса) и повторную доставку `orders.created` (деньги не списываются второй раз):

```bash
./scripts/e2e.sh
```

Готовая **Postman-коллекция**: `postman/vyshmarket.postman_collection.json` (переменная `userId` — пользователь сценария; запросы сгруппированы по шагам сценария).

## Тесты

Юнит-тесты (xUnit) покрывают чистую доменную логику: валидация и расчёт суммы заказа, машина состояний, правила счетов (валидация пополнения, CAS-условие списания), правила платёжного провайдера.

```bash
dotnet test
```

38 тестов: 18 — Order Service, 20 — Payments Service.

## Структура репозитория

```
src/
  VyshMarket.Contracts/          # общие DTO и события, имена стримов/сабджектов
  VyshMarket.Gateway/            # YARP reverse proxy
  VyshMarket.OrderService/       # заказы + outbox + консюмер результатов оплат
  VyshMarket.PaymentsService/    # счета + inbox + CAS-списания + outbox
tests/
  VyshMarket.OrderService.Tests/
  VyshMarket.PaymentsService.Tests/
postman/                         # Postman-коллекция
scripts/e2e.sh                   # сквозная проверка после docker compose up
docker-compose.yml
```

---

*Примечание: ИИ использован для тестов и написания файла README.*