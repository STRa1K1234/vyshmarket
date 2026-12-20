using NATS.Client.Core;
using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using VyshMarket.Contracts;
using VyshMarket.OrderService.Orders;

namespace VyshMarket.OrderService.Nats;

/// <summary>
/// Transactional Outbox диспетчер: периодически забирает
/// неопубликованные события из order_outbox и отправляет их в JetStream.
/// </summary>
public sealed class OutboxDispatcher : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly INatsJSContext _jetStream;
    private readonly OrderRepository _repository;
    private readonly ILogger<OutboxDispatcher> _logger;

    public OutboxDispatcher(
        INatsJSContext jetStream,
        OrderRepository repository,
        ILogger<OutboxDispatcher> logger)
    {
        _jetStream = jetStream;
        _repository = repository;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await EnsureStreamAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var rows = await _repository.GetUnpublishedOutboxAsync(50, stoppingToken);
                foreach (var row in rows)
                {
                    // MsgId = id строки outbox: JetStream отбрасывает дубликат публикации
                    // в окне дедупликации, если сервис упал между publish и пометкой строки.
                    var ack = await _jetStream.PublishAsync(
                        NatsSubjects.OrderCreatedSubject,
                        System.Text.Encoding.UTF8.GetBytes(row.Payload),
                        new NatsRawSerializer<byte[]>(),
                        new NatsJSPubOpts { MsgId = row.Id.ToString() },
                        null,
                        stoppingToken);
                    ack.EnsureSuccess();

                    await _repository.MarkOutboxPublishedAsync(row.Id, stoppingToken);
                    _logger.LogInformation("Outbox event {OutboxId} published", row.Id);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox dispatch failed; retrying in 3 seconds");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task EnsureStreamAsync(CancellationToken stoppingToken)
    {
        await _jetStream.CreateOrUpdateStreamAsync(
            new StreamConfig
            {
                Name = NatsSubjects.OrdersStream,
                Subjects = new[] { NatsSubjects.OrderCreatedSubject },
                Storage = StreamConfigStorage.File,
            },
            stoppingToken);
    }
}