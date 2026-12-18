namespace Auction.Contracts.Events;

/// <summary>Phát ra khi phiên đấu giá kết thúc (thủ công hoặc do hết giờ).</summary>
/// <param name="WinnerName">Người trả giá cao nhất; null nếu không có lượt trả giá nào.</param>
public sealed record AuctionEndedEvent(
    Guid AuctionId,
    string ProductName,
    string? WinnerName,
    decimal FinalPrice,
    DateTime EndedAt)
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public int TotalBids { get; init; }

    /// <summary>"Manual" (gọi API) hoặc "Scheduler" (AuctionExpirationWorker).</summary>
    public string EndedBy { get; init; } = "Scheduler";
}
