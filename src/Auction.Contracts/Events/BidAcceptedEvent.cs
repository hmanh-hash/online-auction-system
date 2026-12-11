namespace Auction.Contracts.Events;

/// <summary>Phát ra khi một lượt trả giá được chấp nhận và đã lưu DB.</summary>
public sealed record BidAcceptedEvent(
    Guid AuctionId,
    string ProductName,
    string BidderName,
    decimal Amount,
    DateTime Timestamp)
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public Guid BidId { get; init; } = Guid.NewGuid();
    public decimal PreviousPrice { get; init; }
    public decimal MinNextBid { get; init; }
    public int TotalBids { get; init; }
}
