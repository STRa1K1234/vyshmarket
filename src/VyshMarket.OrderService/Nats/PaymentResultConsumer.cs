using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.Serializers.Json;
using VyshMarket.Contracts;
using VyshMarket.OrderService.Orders;

namespace VyshMarket.OrderService.Nats;

/// <summary>
/// Фоновый сервис: читает payments.result из JetStream
/// и переводит заказ в Paid / PaymentFailed.
/// </summary>
public sealed class PaymentResultConsumer : BackgroundService
{
    private readonly INatsJSContext _jetStream;
    private readonly OrderRepository _repository;
    private readonly ILogger<PaymentResultConsumer> _logger;

    public PaymentResultConsumer(
        INatsJSContext jetStream,
        OrderRepository repository,
        ILogger<PaymentResultConsumer> logger)
    {
        _jetStream = jetStream;
        _repository = repository;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EnsureStreamAsync(stoppingToken);

        var consumer = await _jetStream.CreateOrUpdateConsumerAsync(
            NatsSubjects.PaymentsStream,
            new ConsumerConfig
            {
                DurableName = NatsSubjects.OrderServiceConsumer,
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
                    new NatsJsonSerializer<PaymentResultEvent>(EventJsonOptions.Value),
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
                _logger.LogError(ex, "Payment result consumer failed; retrying in 3 seconds");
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

    private async Task HandleAsync(INatsJSMsg<PaymentResultEvent> message, CancellationToken stoppingToken)
    {
        var result = message.Data;
        if (result is not null)
        {
            var order = await _repository.GetByIdAsync(result.OrderId, stoppingToken);
            if (order is not null)
            {
                var next = OrderStateMachine.ApplyPaymentResult(order.Status, result);
                if (next != order.Status
                    && await _repository.TryUpdateStatusAsync(order.Id, order.Status, next, stoppingToken))
                {
                    _logger.LogInformation("Order {OrderId}: status -> {Status}", order.Id, next);
                }
                else
                {
                    _logger.LogInformation("Order {OrderId}: result already applied, skipping", order.Id);
                }
            }
        }

        await message.AckAsync(null, stoppingToken);
    }

    private async Task EnsureStreamAsync(CancellationToken stoppingToken)
    {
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