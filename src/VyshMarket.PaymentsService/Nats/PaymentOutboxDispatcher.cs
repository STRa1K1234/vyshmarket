using NATS.Client.JetStream;
using NATS.Client.JetStream.Models;
using NATS.Client.Core;
using VyshMarket.Contracts;
using VyshMarket.PaymentsService.Payments;

namespace VyshMarket.PaymentsService.Nats;

/// <summary>
/// Transactional Outbox диспетчер: забирает неопубликованные
/// результаты оплат из payment_outbox и отправляет их в JetStream.
/// </summary>
public sealed class PaymentOutboxDispatcher : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly INatsJSContext _jetStream;
    private readonly PaymentRepository _repository;
    private readonly ILogger<PaymentOutboxDispatcher> _logger;

    public PaymentOutboxDispatcher(
        INatsJSContext jetStream,
        PaymentRepository repository,
        ILogger<PaymentOutboxDispatcher> logger)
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
                        NatsSubjects.PaymentResultSubject,
                        System.Text.Encoding.UTF8.GetBytes(row.Payload),
                        new NatsRawSerializer<byte[]>(),
                        new NatsJSPubOpts { MsgId = row.Id.ToString() },
                        null,
                        stoppingToken);
                    ack.EnsureSuccess();

                    await _repository.MarkOutboxPublishedAsync(row.Id, stoppingToken);
                    _logger.LogInformation("Payment outbox event {OutboxId} published", row.Id);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Payment outbox dispatch failed; retrying in 3 seconds");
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
                Name = NatsSubjects.PaymentsStream,
                Subjects = new[] { NatsSubjects.PaymentResultSubject },
                Storage = StreamConfigStorage.File,
            },
            stoppingToken);
    }
}