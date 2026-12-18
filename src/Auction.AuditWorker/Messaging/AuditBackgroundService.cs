using System.Text;
using System.Text.Json;
using Auction.AuditWorker.Data;
using Auction.AuditWorker.Entities;
using Auction.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Auction.AuditWorker.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";
    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
}

/// <summary>
/// BackgroundService lắng nghe RabbitMQ (exchange fanout "auction.events", queue "auction.audit.queue")
/// với autoAck: false để lưu vết lịch sử trả giá (BidAcceptedEvent) bất đồng bộ vào bảng BidHistories.
/// </summary>
public sealed class AuditBackgroundService(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<AuditBackgroundService> logger) : BackgroundService
{
    private IConnection? _connection;
    private IModel? _channel;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        var factory = new ConnectionFactory
        {
            HostName = o.HostName,
            Port = o.Port,
            UserName = o.UserName,
            Password = o.Password,
            VirtualHost = o.VirtualHost,
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = true,
            TopologyRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
            ClientProvidedName = "auction-audit-worker"
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _connection ??= factory.CreateConnection();
                _channel = _connection.CreateModel();

                // Khai báo exchange fanout "auction.events" và queue riêng "auction.audit.queue"
                _channel.ExchangeDeclare(EventTopology.Exchange, ExchangeType.Fanout, durable: true, autoDelete: false);
                _channel.QueueDeclare(EventTopology.AuditQueue, durable: true, exclusive: false, autoDelete: false);
                _channel.QueueBind(EventTopology.AuditQueue, EventTopology.Exchange, routingKey: string.Empty);
                _channel.BasicQos(0, 20, false);

                var consumer = new AsyncEventingBasicConsumer(_channel);
                consumer.Received += (_, ea) => HandleMessageAsync(ea, stoppingToken);
                _channel.BasicConsume(EventTopology.AuditQueue, autoAck: false, consumer);

                logger.LogInformation(
                    "AuditBackgroundService listening on queue '{Queue}' bound to fanout exchange '{Exchange}' ({Host}:{Port})",
                    EventTopology.AuditQueue, EventTopology.Exchange, o.HostName, o.Port);

                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (BrokerUnreachableException ex)
            {
                logger.LogWarning("RabbitMQ not reachable: {Message}. Retrying in 3s...", ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "AuditBackgroundService failed. Restarting in 5s...");
                _channel?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleMessageAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        var channel = _channel!;
        var eventType = ea.BasicProperties?.Type;
        var rawJson = Encoding.UTF8.GetString(ea.Body.Span);

        try
        {
            // Sự kiện kết thúc phiên: ghi log audit kèm người thắng cuộc
            if (eventType == nameof(AuctionEndedEvent))
            {
                var ended = EventSerializer.Deserialize<AuctionEndedEvent>(ea.Body.Span)
                            ?? throw new InvalidDataException("Empty AuctionEndedEvent payload.");
                var winner = string.IsNullOrWhiteSpace(ended.WinnerName) ? "Không có người trả giá" : ended.WinnerName;

                logger.LogInformation(
                    "[AUDIT] AuctionEnded | AuctionId={AuctionId} | Product='{Product}' | Winner='{Winner}' | FinalPrice={Price:N2} | EndedAt={EndedAt:O} | EndedBy={EndedBy} | TotalBids={TotalBids}",
                    ended.AuctionId, ended.ProductName, winner, ended.FinalPrice, ended.EndedAt, ended.EndedBy, ended.TotalBids);

                channel.BasicAck(ea.DeliveryTag, multiple: false);
                return;
            }

            // Bỏ qua các event khác trên exchange fanout (vd: AuctionCreatedEvent)
            if (!string.IsNullOrEmpty(eventType) && eventType != nameof(BidAcceptedEvent))
            {
                channel.BasicAck(ea.DeliveryTag, multiple: false);
                return;
            }

            var bidEvent = EventSerializer.Deserialize<BidAcceptedEvent>(ea.Body.Span)
                           ?? throw new InvalidDataException("Empty BidAcceptedEvent payload.");

            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AuctionDbContext>();

            var bidId = bidEvent.BidId != Guid.Empty ? bidEvent.BidId : Guid.NewGuid();
            var exists = await db.BidHistories.AnyAsync(b => b.Id == bidId, ct);
            if (!exists)
            {
                db.BidHistories.Add(new BidHistory
                {
                    Id = bidId,
                    AuctionId = bidEvent.AuctionId,
                    BidderName = bidEvent.BidderName,
                    Amount = bidEvent.Amount,
                    CreatedAt = DateTime.SpecifyKind(bidEvent.Timestamp, DateTimeKind.Utc)
                });

                await db.SaveChangesAsync(ct);
            }

            logger.LogInformation(
                "[AUDIT] BidAccepted saved | BidId={BidId} | AuctionId={AuctionId} | Product='{Product}' | Bidder='{Bidder}' | Amount={Amount:N2} | Time={Time:O}",
                bidId, bidEvent.AuctionId, bidEvent.ProductName, bidEvent.BidderName, bidEvent.Amount, bidEvent.Timestamp);

            channel.BasicAck(ea.DeliveryTag, multiple: false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            logger.LogError(ex, "[AUDIT] Malformed message discarded (no requeue): {Payload}", rawJson);
            channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            logger.LogInformation("[AUDIT] Duplicate BidHistory record skipped - acking message.");
            channel.BasicAck(ea.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            // Lỗi kết nối DB tạm thời hoặc lỗi không mong muốn -> Nack + requeue để thử lại
            logger.LogError(ex, "[AUDIT] Transient error saving BidHistory. Nacking with requeue=true...");
            await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
            channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: true);
        }
    }

    public override void Dispose()
    {
        try { _channel?.Close(); _connection?.Close(); } catch { /* ignore */ }
        _channel?.Dispose();
        _connection?.Dispose();
        base.Dispose();
    }
}
