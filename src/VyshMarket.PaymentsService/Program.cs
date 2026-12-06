using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Net;
using Npgsql;
using VyshMarket.PaymentsService.Nats;
using VyshMarket.PaymentsService.Payments;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var natsUrl = builder.Configuration.GetConnectionString("Nats") ?? "nats://localhost:4222";

builder.Services.AddSingleton(_ => new NpgsqlDataSourceBuilder(connectionString).Build());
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

app.Run();

/// <summary>Создаёт схему БД при старте сервиса.</summary>
internal sealed class PaymentsDbBootstrapper : BackgroundService
{
    private readonly NpgsqlDataSource _dataSource;

    public PaymentsDbBootstrapper(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        PaymentsDbInitializer.InitializeAsync(_dataSource, stoppingToken);
}