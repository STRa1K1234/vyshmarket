using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.Serializers.Json;
using VyshMarket.Contracts;
using VyshMarket.PaymentsService.Payments;

namespace VyshMarket.PaymentsService.Nats;

/// <summary>
/// Фоновый сервис: читает orders.created из JetStream,
/// обрабатывает оплату и публикует payments.result.
/// </summary>
public sealed class OrderCreatedConsumer : BackgroundService
{
    private readonly INatsJSContext _jetStream;
    private readonly PaymentRepository _repository;
    private readonly ILogger<OrderCreatedConsumer> _logger;

    public OrderCreatedConsumer(
        INatsJSContext jetStream,
        PaymentRepository repository,
        ILogger<OrderCreatedConsumer> logger)
    {
        _jetStream = jetStream;
        _repository = repository;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EnsureStreamsAsync(stoppingToken);

        var consumer = await _jetStream.CreateOrUpdateConsumerAsync(
            NatsSubjects.OrdersStream,
            new ConsumerConfig
            {
                DurableName = NatsSubjects.PaymentsServiceConsumer,
                AckPolicy = ConsumerConfigAckPolicy.Explicit,
                DeliverPolicy = ConsumerConfigDeliverPolicy.All,
                MaxDeliver = 10,
            },
            stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var message in consumer.ConsumeAsync(
                    new NatsJsonSerializer<OrderCreatedEvent>(),
                    new NatsJSConsumeOpts(),
                    stoppingToken))
                {
                    await HandleAsync(message, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Order created consumer failed; retrying in 3 seconds");
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleAsync(INatsJSMsg<OrderCreatedEvent> message, CancellationToken stoppingToken)
    {
        var created = message.Data;
        if (created is not null)
        {
            // Идемпотентность: повторная доставка того же заказа пропускается.
            if (await _repository.ExistsByOrderIdAsync(created.OrderId, stoppingToken))
            {
                _logger.LogInformation("Order {OrderId}: already processed, skipping", created.OrderId);
            }
            else
            {
                var (succeeded, reason) = PaymentRules.Process(created.TotalAmount, created.CustomerName);

                var payment = new Payment
                {
                    Id = Guid.NewGuid(),
                    OrderId = created.OrderId,
                    Amount = created.TotalAmount,
                    Succeeded = succeeded,
                    FailureReason = reason,
                    ProcessedAt = DateTimeOffset.UtcNow,
                };

                var result = new PaymentResultEvent
                {
                    OrderId = created.OrderId,
                    Succeeded = succeeded,
                    FailureReason = reason,
                    ProcessedAt = payment.ProcessedAt,
                };

                // Transactional Outbox: платёж и событие результата — одна транзакция,
                // публикацию в NATS выполняет PaymentOutboxDispatcher.
                await _repository.InsertAsync(payment, result, stoppingToken);

                _logger.LogInformation(
                    "Order {OrderId}: payment {Result}",
                    created.OrderId,
                    succeeded ? "succeeded" : $"failed ({reason})");
            }
        }

        await message.AckAsync(null, stoppingToken);
    }

    private async Task EnsureStreamsAsync(CancellationToken stoppingToken)
    {
        await _jetStream.CreateOrUpdateStreamAsync(
            new StreamConfig
            {
                Name = NatsSubjects.OrdersStream,
                Subjects = new[] { NatsSubjects.OrderCreatedSubject },
                Storage = StreamConfigStorage.File,
            },
            stoppingToken);

        await _jetStream.CreateOrUpdateStreamAsync(
            new StreamConfig
            {
                Name = NatsSubjects.PaymentsStream,
                Subjects = new[] { NatsSubjects.PaymentResultSubject },
                Storage = StreamConfigStorage.File,
            },
            stoppingToken);
    }
}