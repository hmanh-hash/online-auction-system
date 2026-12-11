namespace Auction.Contracts.Events;

/// <summary>Phát ra khi một phiên đấu giá mới được tạo.</summary>
public sealed record AuctionCreatedEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;

    public Guid Id { get; init; }
    public string ProductName { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public decimal StartingPrice { get; init; }
    public decimal CurrentPrice { get; init; }
    public decimal MinStepPrice { get; init; }
    public decimal MinNextBid { get; init; }
    public DateTime StartTime { get; init; }
    public DateTime EndTime { get; init; }
    public string Status { get; init; } = "Pending";
    public string? WinnerId { get; init; }
    public int TotalBids { get; init; }
    public string? HighestBidder { get; init; }
    public DateTime CreatedAt { get; init; }
}
