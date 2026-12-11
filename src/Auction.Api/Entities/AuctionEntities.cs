namespace Auction.Api.Entities;

public enum AuctionStatus
{
    Active = 0,
    Ended = 1
}

/// <summary>Phiên đấu giá (bảng "Auctions").</summary>
public class AuctionItem
{
    public Guid Id { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal StartingPrice { get; set; }
    public decimal CurrentPrice { get; set; }
    public string? HighestBidder { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public AuctionStatus Status { get; set; }

    /// <summary>
    /// Concurrency token ánh xạ tới cột hệ thống "xmin" của PostgreSQL (không tạo thêm cột).
    /// Dùng cho Optimistic Concurrency khi nhiều người đặt giá cùng lúc.
    /// </summary>
    public uint Version { get; set; }

    public List<BidHistory> BidHistories { get; set; } = new();
}

/// <summary>Lịch sử trả giá (bảng "BidHistories").</summary>
public class BidHistory
{
    public Guid Id { get; set; }
    public Guid AuctionId { get; set; }
    public string BidderName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime CreatedAt { get; set; }

    public AuctionItem? Auction { get; set; }
}
