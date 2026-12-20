using Dapper;
using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Npgsql;
using VyshMarket.Contracts;
using VyshMarket.OrderService.Nats;
using VyshMarket.OrderService.Orders;

// Колонки БД в snake_case (user_id) -> свойства в PascalCase (UserId).
DefaultTypeMap.MatchNamesWithUnderscores = true;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var natsUrl = builder.Configuration.GetConnectionString("Nats") ?? "nats://localhost:4222";

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
builder.Services.AddSingleton<OrderRepository>();

var natsConnection = new NatsConnection(new NatsOpts
{
    Url = natsUrl,
});
var jetStream = natsConnection.CreateJetStreamContext();

builder.Services.AddSingleton(_ => natsConnection);
builder.Services.AddSingleton<INatsJSContext>(jetStream);
builder.Services.AddHostedService<PaymentResultConsumer>();
builder.Services.AddHostedService<OutboxDispatcher>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { service = "order-service", status = "ok" }))
    .WithName("Health");

app.MapPost("/orders", async (
    CreateOrderRequest request,
    OrderRepository repository,
    CancellationToken ct) =>
{
    if (!OrderRules.Validate(request, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var order = new Order
    {
        Id = Guid.NewGuid(),
        UserId = request.UserId,
        CustomerName = request.CustomerName,
        TotalAmount = OrderRules.CalculateTotal(request),
        // Заказ сразу уходит на оплату (событие — через outbox).
        Status = OrderStatus.AwaitingPayment,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    var orderCreated = new OrderCreatedEvent
    {
        OrderId = order.Id,
        UserId = order.UserId,
        CustomerName = order.CustomerName,
        TotalAmount = order.TotalAmount,
        CreatedAt = order.CreatedAt,
    };

    // Transactional Outbox: заказ и событие фиксируются одной транзакцией,
    // публикацию в NATS выполняет OutboxDispatcher.
    await repository.InsertAsync(order, orderCreated, ct);

    return Results.Created($"/orders/{order.Id}", new OrderDto
    {
        Id = order.Id,
        UserId = order.UserId,
        CustomerName = order.CustomerName,
        TotalAmount = order.TotalAmount,
        Status = order.Status,
        CreatedAt = order.CreatedAt,
    });
})
.WithName("CreateOrder");

app.MapGet("/orders", async (
    Guid? userId,
    OrderRepository repository,
    CancellationToken ct) =>
{
    // user_id приходит в каждом запросе: список заказов — только заказы этого пользователя.
    if (userId is null || userId == Guid.Empty)
    {
        return Results.BadRequest(new { error = "Query parameter userId is required." });
    }

    var orders = await repository.GetByUserIdAsync(userId.Value, 100, ct);
    return Results.Ok(orders.Select(o => new OrderDto
    {
        Id = o.Id,
        UserId = o.UserId,
        CustomerName = o.CustomerName,
        TotalAmount = o.TotalAmount,
        Status = o.Status,
        CreatedAt = o.CreatedAt,
    }));
})
.WithName("ListOrders");

app.MapGet("/orders/{id:guid}", async (
    Guid id,
    Guid? userId,
    OrderRepository repository,
    CancellationToken ct) =>
{
    var order = await repository.GetByIdAsync(id, ct);

    // Если передан userId, чужой заказ не показываем.
    return order is null || (userId is not null && order.UserId != userId)
        ? Results.NotFound(new { error = "Order not found." })
        : Results.Ok(new OrderDto
        {
            Id = order.Id,
            UserId = order.UserId,
            CustomerName = order.CustomerName,
            TotalAmount = order.TotalAmount,
            Status = order.Status,
            CreatedAt = order.CreatedAt,
        });
})
.WithName("GetOrder");

// Схема БД создаётся до старта HTTP и фоновых консюмеров/диспетчеров.
await DbInitializer.InitializeAsync(
    app.Services.GetRequiredService<NpgsqlDataSource>(),
    app.Logger,
    CancellationToken.None);

app.Run();