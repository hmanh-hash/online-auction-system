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
/// Consumer RabbitMQ chạy trong dịch vụ Auction.Hub:
/// nhận mọi sự kiện từ exchange Topic "auction.events" qua một queue exclusive riêng của từng instance
/// rồi đẩy realtime tới các client SignalR.
/// </summary>
public sealed class AuctionEventsSignalRConsumer(
    IOptions<RabbitMqOptions> options,
    IHubContext<AuctionHub> hub,
    ILogger<AuctionEventsSignalRConsumer> logger) : BackgroundService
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
            ClientProvidedName = "auction-hub"
        };

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _connection ??= factory.CreateConnection();
                _channel = _connection.CreateModel();

                _channel.ExchangeDeclare(EventTopology.Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
                var queueName = _channel.QueueDeclare(queue: string.Empty, durable: false, exclusive: true, autoDelete: true).QueueName;
                _channel.QueueBind(queueName, EventTopology.Exchange, EventTopology.AllEventsBindingKey);
                _channel.BasicQos(0, 50, false);

                var consumer = new AsyncEventingBasicConsumer(_channel);
                consumer.Received += (_, ea) => HandleAsync(ea, stoppingToken);
                _channel.BasicConsume(queueName, autoAck: false, consumer);

                logger.LogInformation("Auction.Hub consumer listening on queue {Queue} ({Host}:{Port})",
                    queueName, o.HostName, o.Port);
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
                logger.LogError(ex, "Auction.Hub consumer failed. Restarting in 5s...");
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
            var type = ea.BasicProperties?.Type ?? ea.RoutingKey;
            switch (type)
            {
                case nameof(BidAcceptedEvent):
                case EventTopology.BidAcceptedRoutingKey:
                {
                    var e = EventSerializer.Deserialize<BidAcceptedEvent>(ea.Body.Span)!;
                    await hub.Clients.Group(AuctionHub.GroupName(e.AuctionId)).SendAsync("BidAccepted", e, ct);
                    await hub.Clients.All.SendAsync("AuctionUpdated", new
                    {
                        id = e.AuctionId,
                        currentPrice = e.Amount,
                        minNextBid = e.MinNextBid,
                        totalBids = e.TotalBids,
                        highestBidder = e.BidderName
                    }, ct);
                    break;
                }
                case nameof(AuctionEndedEvent):
                case EventTopology.AuctionEndedRoutingKey:
                {
                    var e = EventSerializer.Deserialize<AuctionEndedEvent>(ea.Body.Span)!;
                    await hub.Clients.Group(AuctionHub.GroupName(e.AuctionId)).SendAsync("AuctionEnded", e, ct);
                    await hub.Clients.All.SendAsync("AuctionUpdated", new
                    {
                        id = e.AuctionId,
                        status = "Ended",
                        winnerId = e.WinnerId,
                        currentPrice = e.FinalPrice,
                        totalBids = e.TotalBids,
                        endTime = e.EndedAt
                    }, ct);
                    break;
                }
                case nameof(AuctionCreatedEvent):
                case EventTopology.AuctionCreatedRoutingKey:
                {
                    var e = EventSerializer.Deserialize<AuctionCreatedEvent>(ea.Body.Span)!;
                    await hub.Clients.All.SendAsync("AuctionCreated", e, ct);
                    break;
                }
                case nameof(AuctionStatusChangedEvent):
                case EventTopology.AuctionStatusChangedRoutingKey:
                {
                    var e = EventSerializer.Deserialize<AuctionStatusChangedEvent>(ea.Body.Span)!;
                    await hub.Clients.All.SendAsync("AuctionStatusChanged", new { id = e.Id, status = e.Status }, ct);
                    break;
                }
                default:
                    logger.LogWarning("Unknown event type {Type}", type);
                    break;
            }

            channel.BasicAck(ea.DeliveryTag, multiple: false);
        }
        catch (Exception ex)
        {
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
