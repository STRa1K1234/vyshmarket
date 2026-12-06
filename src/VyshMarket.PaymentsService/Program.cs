using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Npgsql;
using VyshMarket.Contracts;
using VyshMarket.PaymentsService.Nats;
using VyshMarket.PaymentsService.Payments;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var natsUrl = builder.Configuration.GetConnectionString("Nats") ?? "nats://localhost:4222";

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
builder.Services.AddSingleton<AccountRepository>();
builder.Services.AddSingleton<PaymentRepository>();
builder.Services.AddHostedService<PaymentsDbBootstrapper>();

var natsConnection = new NatsConnection(new NatsOpts
{
    Url = natsUrl,
});
var jetStream = natsConnection.CreateJetStreamContext();

builder.Services.AddSingleton(_ => natsConnection);
builder.Services.AddSingleton<INatsJSContext>(jetStream);
builder.Services.AddHostedService<OrderCreatedConsumer>();
builder.Services.AddHostedService<PaymentOutboxDispatcher>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { service = "payments-service", status = "ok" }))
    .WithName("Health");

// --- Счета пользователей ---

app.MapPost("/accounts", async (
    CreateAccountRequest request,
    AccountRepository repository,
    CancellationToken ct) =>
{
    if (request.UserId == Guid.Empty)
    {
        return Results.BadRequest(new { error = "UserId is required." });
    }

    if (!AccountRules.ValidateInitialBalance(request.InitialBalance, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var (account, created) = await repository.CreateAsync(request.UserId, request.InitialBalance, ct);
    var dto = ToDto(account);
    return created
        ? Results.Created($"/accounts/{account.UserId}", dto)
        : Results.Ok(dto); // идемпотентно: счёт уже существует
})
.WithName("CreateAccount");

app.MapGet("/accounts/{userId:guid}", async (
    Guid userId,
    AccountRepository repository,
    CancellationToken ct) =>
{
    var account = await repository.GetByUserIdAsync(userId, ct);
    return account is null
        ? Results.NotFound(new { error = "Account not found." })
        : Results.Ok(ToDto(account));
})
.WithName("GetAccount");

app.MapPost("/accounts/{userId:guid}/deposits", async (
    Guid userId,
    DepositRequest request,
    AccountRepository repository,
    CancellationToken ct) =>
{
    if (!AccountRules.ValidateDepositAmount(request.Amount, out var error))
    {
        return Results.BadRequest(new { error });
    }

    var deposited = await repository.DepositAsync(userId, request.Amount, ct);
    return deposited
        ? Results.Ok(ToDto((await repository.GetByUserIdAsync(userId, ct))!))
        : Results.NotFound(new { error = "Account not found." });
})
.WithName("Deposit");

app.MapGet("/accounts/{userId:guid}/payments", async (
    Guid userId,
    AccountRepository repository,
    CancellationToken ct) =>
{
    var payments = await repository.GetPaymentsByUserIdAsync(userId, 100, ct);
    return Results.Ok(payments);
})
.WithName("GetAccountPayments");

app.Run();

static AccountDto ToDto(Account account) => new()
{
    UserId = account.UserId,
    Balance = account.Balance,
    CreatedAt = account.CreatedAt,
    UpdatedAt = account.UpdatedAt,
};

/// <summary>Создаёт схему БД при старте сервиса.</summary>
internal sealed class PaymentsDbBootstrapper : BackgroundService
{
    private readonly NpgsqlDataSource _dataSource;

    public PaymentsDbBootstrapper(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        PaymentsDbInitializer.InitializeAsync(_dataSource, stoppingToken);
}