namespace Auction.Contracts.Events;

/// <summary>
/// Cấu hình topology RabbitMQ dùng chung giữa Publisher và các Consumer.
/// Exchange kiểu Fanout ("auction.events", durable: true):
///  - Queue exclusive của mỗi instance Auction.Hub       -> đẩy toàn bộ sự kiện realtime lên SignalR
///  - Queue durable "auction.audit.queue"                -> Auction.AuditWorker lưu BidHistories
/// </summary>
public static class EventTopology
{
    public const string Exchange = "auction.events";

    /// <summary>Queue bền vững của Auction.AuditWorker.</summary>
    public const string AuditQueue = "auction.audit.queue";
}
