namespace Auction.Contracts.Events;

/// <summary>
/// Cấu hình topology RabbitMQ dùng chung giữa Publisher và các Consumer.
/// Exchange kiểu Topic:
///  - Queue exclusive của mỗi instance Auction.Hub       -> bind "auction.#" (đẩy toàn bộ realtime lên SignalR)
///  - Queue durable của Auction.AuditWorker              -> bind bid.accepted & ended (ghi lịch sử kiểm toán)
/// </summary>
public static class EventTopology
{
    public const string Exchange = "auction.events";

    public const string AuctionCreatedRoutingKey = "auction.created";
    public const string AuctionStatusChangedRoutingKey = "auction.status.changed";
    public const string BidAcceptedRoutingKey = "auction.bid.accepted";
    public const string AuctionEndedRoutingKey = "auction.ended";

    /// <summary>Binding key nhận mọi sự kiện của domain đấu giá.</summary>
    public const string AllEventsBindingKey = "auction.#";

    /// <summary>Queue bền vững của Auction.AuditWorker.</summary>
    public const string AuditQueue = "audit.auction-events";
}
