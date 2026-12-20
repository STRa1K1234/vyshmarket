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
                AckWait = TimeSpan.FromSeconds(30),
            },
            stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await foreach (var message in consumer.ConsumeAsync(
                    new NatsJsonSerializer<OrderCreatedEvent>(EventJsonOptions.Value),
                    new NatsJSConsumeOpts { MaxMsgs = 100 },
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
            // Идемпотентность: Transactional Inbox + CAS-списание в одной
            // транзакции (см. PaymentRepository.ProcessOrderCreatedAsync).
            // Повторная доставка того же заказа пропускается.
            var result = await _repository.ProcessOrderCreatedAsync(created, stoppingToken);
            if (result is null)
            {
                _logger.LogInformation(
                    "Order {OrderId}: duplicate message, skipping",
                    created.OrderId);
            }
            else
            {
                _logger.LogInformation(
                    "Order {OrderId}: payment {Result}",
                    created.OrderId,
                    result.Succeeded ? "succeeded" : $"failed ({result.FailureReason})");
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