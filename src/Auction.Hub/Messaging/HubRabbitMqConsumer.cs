using Auction.Contracts.Events;
using Auction.Hub.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Auction.Hub.Messaging;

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
/// Lắng nghe exchange fanout "auction.events" qua queue riêng "auction.hub.queue".
/// Vì exchange là fanout, mỗi queue bind vào đều nhận MỘT BẢN SAO của mọi message
/// => chạy song song với "auction.audit.queue" mà không tranh chấp message.
/// </summary>
public sealed class HubRabbitMqConsumer(
    IOptions<RabbitMqOptions> options,
    IHubContext<AuctionSignalRHub> hub,
    ILogger<HubRabbitMqConsumer> logger) : BackgroundService
{
    public const string QueueName = "auction.hub.queue";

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
            ClientProvidedName = "auction-hub"
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _connection ??= factory.CreateConnection();
                _channel = _connection.CreateModel();

                _channel.ExchangeDeclare(EventTopology.Exchange, ExchangeType.Fanout, durable: true, autoDelete: false);
                _channel.QueueDeclare(QueueName, durable: true, exclusive: false, autoDelete: false);
                _channel.QueueBind(QueueName, EventTopology.Exchange, routingKey: string.Empty);
                _channel.BasicQos(0, 50, false);

                var consumer = new AsyncEventingBasicConsumer(_channel);
                consumer.Received += (_, ea) => HandleAsync(ea, stoppingToken);
                _channel.BasicConsume(QueueName, autoAck: false, consumer);

                logger.LogInformation("HubRabbitMqConsumer listening on queue '{Queue}' bound to fanout '{Exchange}' ({Host}:{Port})",
                    QueueName, EventTopology.Exchange, o.HostName, o.Port);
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
                logger.LogError(ex, "HubRabbitMqConsumer failed. Restarting in 5s...");
                _channel?.Dispose();
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        var channel = _channel!;
        try
        {
            switch (ea.BasicProperties?.Type)
            {
                case nameof(BidAcceptedEvent):
                {
                    var e = EventSerializer.Deserialize<BidAcceptedEvent>(ea.Body.Span)!;
                    var group = AuctionSignalRHub.GroupName(e.AuctionId);

                    // Gửi giá mới tới group của phiên đấu giá
                    await hub.Clients.Group(group).SendAsync("ReceiveNewBid", e, ct);

                    // Broadcast tóm tắt để các client đang xem danh sách cập nhật giá
                    await hub.Clients.All.SendAsync("AuctionUpdated", new
                    {
                        id = e.AuctionId,
                        currentPrice = e.Amount,
                        minNextBid = e.MinNextBid,
                        totalBids = e.TotalBids,
                        highestBidder = e.BidderName
                    }, ct);

                    logger.LogInformation("ReceiveNewBid -> group {Group}: {Bidder} bid {Amount}", group, e.BidderName, e.Amount);
                    break;
                }
                case nameof(AuctionEndedEvent):
                {
                    var e = EventSerializer.Deserialize<AuctionEndedEvent>(ea.Body.Span)!;
                    var group = AuctionSignalRHub.GroupName(e.AuctionId);

                    // Thông báo kết thúc phiên + người thắng tới group của phiên
                    await hub.Clients.Group(group).SendAsync("AuctionEnded", e, ct);

                    // Broadcast để danh sách phiên đổi trạng thái ngay
                    await hub.Clients.All.SendAsync("AuctionUpdated", new
                    {
                        id = e.AuctionId,
                        status = "Ended",
                        winnerId = e.WinnerName,
                        currentPrice = e.FinalPrice,
                        totalBids = e.TotalBids,
                        endTime = e.EndedAt
                    }, ct);

                    logger.LogInformation("AuctionEnded -> group {Group}: winner {Winner} @ {Price}",
                        group, e.WinnerName ?? "(none)", e.FinalPrice);
                    break;
                }
                case nameof(AuctionCreatedEvent):
                {
                    var e = EventSerializer.Deserialize<AuctionCreatedEvent>(ea.Body.Span)!;
                    await hub.Clients.All.SendAsync("AuctionCreated", e, ct);
                    break;
                }
                default:
                    logger.LogDebug("Ignored event type {Type}", ea.BasicProperties?.Type);
                    break;
            }

            channel.BasicAck(ea.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
            // Realtime push là best-effort: không requeue để tránh lặp vô hạn
            logger.LogError(ex, "Failed to push event to SignalR clients");
            channel.BasicNack(ea.DeliveryTag, multiple: false, requeue: false);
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
