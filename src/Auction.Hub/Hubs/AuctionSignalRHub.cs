using Microsoft.AspNetCore.SignalR;

namespace Auction.Hub.Hubs;

/// <summary>
/// SignalR Hub (route: /hubs/auction). Client gọi JoinAuctionGroup(auctionId) để nhận realtime
/// sự kiện "ReceiveNewBid" của riêng phiên đấu giá đó. Tên group = auctionId.ToString().
/// </summary>
public sealed class AuctionSignalRHub(ILogger<AuctionSignalRHub> logger) : Microsoft.AspNetCore.SignalR.Hub
{
    /// <summary>Chuẩn hoá tên group: Guid.ToString() (dạng "D", chữ thường).</summary>
    public static string GroupName(Guid auctionId) => auctionId.ToString();

    public async Task JoinAuctionGroup(string auctionId)
    {
        var group = GroupName(Parse(auctionId));
        await Groups.AddToGroupAsync(Context.ConnectionId, group);
        logger.LogInformation("Connection {ConnectionId} joined group {Group}", Context.ConnectionId, group);
    }

    public async Task LeaveAuctionGroup(string auctionId)
    {
        var group = GroupName(Parse(auctionId));
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, group);
        logger.LogInformation("Connection {ConnectionId} left group {Group}", Context.ConnectionId, group);
    }

    public override Task OnConnectedAsync()
    {
        logger.LogInformation("Client connected: {ConnectionId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("Client disconnected: {ConnectionId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    private static Guid Parse(string auctionId) =>
        Guid.TryParse(auctionId, out var id) ? id : throw new HubException("auctionId không hợp lệ.");
}
