using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Npgsql;
using VyshMarket.Contracts;
using VyshMarket.OrderService.Nats;
using VyshMarket.OrderService.Orders;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var natsUrl = builder.Configuration.GetConnectionString("Nats") ?? "nats://localhost:4222";

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
builder.Services.AddSingleton<OrderRepository>();
builder.Services.AddHostedService<DbBootstrapper>();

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
    OrderRepository repository,
    CancellationToken ct) =>
{
    var orders = await repository.GetAllAsync(100, ct);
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
    OrderRepository repository,
    CancellationToken ct) =>
{
    var order = await repository.GetByIdAsync(id, ct);
    return order is null
        ? Results.NotFound()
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

app.Run();

/// <summary>Создаёт схему БД при старте сервиса.</summary>
internal sealed class DbBootstrapper : BackgroundService
{
    private readonly NpgsqlDataSource _dataSource;

    public DbBootstrapper(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        DbInitializer.InitializeAsync(_dataSource, stoppingToken);
}