namespace Auction.Contracts.Events;

/// <summary>Phát ra khi trạng thái phiên đấu giá thay đổi (vd: Pending -> Active).</summary>
public sealed record AuctionStatusChangedEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;

    public Guid Id { get; init; }
    public string Status { get; init; } = string.Empty;
}
