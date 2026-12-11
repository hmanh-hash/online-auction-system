using Auction.Contracts.Events;
using RabbitMQ.Client;

namespace Auction.Api.Messaging;

public interface IRabbitMqPublisher
{
    Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : class;
}

/// <summary>Publisher kết nối RabbitMQ, khai báo Exchange fanout "auction.events" (durable: true) và bật Publisher Confirms.</summary>
public sealed class RabbitMqPublisher(RabbitMqConnectionProvider connectionProvider, ILogger<RabbitMqPublisher> logger)
    : IRabbitMqPublisher, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1); // IModel không thread-safe
    private IModel? _channel;

    public async Task PublishAsync<T>(T @event, CancellationToken ct = default) where T : class
    {
        var body = EventSerializer.Serialize(@event);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));

        await _gate.WaitAsync(timeout.Token);
        try
        {
            var channel = await EnsureChannelAsync(timeout.Token);

            var props = channel.CreateBasicProperties();
            props.Persistent = true;
            props.ContentType = "application/json";
            props.Type = typeof(T).Name;
            props.MessageId = Guid.NewGuid().ToString();
            props.Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

            channel.BasicPublish(EventTopology.Exchange, routingKey: string.Empty, mandatory: false, props, body);
            channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));

            logger.LogInformation("Published {EventType} to fanout exchange {Exchange}", typeof(T).Name, EventTopology.Exchange);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IModel> EnsureChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;

        _channel?.Dispose();
        var connection = await connectionProvider.GetConnectionAsync(ct);
        var channel = connection.CreateModel();
        channel.ConfirmSelect();
        RabbitMqTopology.Declare(channel);
        _channel = channel;
        return channel;
    }

    public void Dispose()
    {
        try { _channel?.Close(); } catch { /* ignore */ }
        _channel?.Dispose();
        _gate.Dispose();
    }
}
