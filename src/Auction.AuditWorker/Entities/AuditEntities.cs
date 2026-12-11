namespace Auction.AuditWorker.Entities;

/// <summary>Lịch sử trả giá (bảng "BidHistories" dùng chung schema với Auction.Api).</summary>
public class BidHistory
{
    public Guid Id { get; set; }
    public Guid AuctionId { get; set; }
    public string BidderName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }
}
