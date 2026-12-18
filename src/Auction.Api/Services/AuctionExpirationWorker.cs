using Microsoft.Extensions.Options;

namespace Auction.Api.Services;

public sealed class AuctionExpirationOptions
{
    public const string SectionName = "AuctionExpiration";
    public int ScanIntervalSeconds { get; set; } = 5;
}

/// <summary>
/// BackgroundService chạy định kỳ (mặc định 5 giây):
/// quét các phiên Status == Active và EndTime &lt;= UtcNow, chuyển sang Ended, lưu DB
/// và publish AuctionEndedEvent lên exchange fanout "auction.events".
/// </summary>
public sealed class AuctionExpirationWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AuctionExpirationOptions> options,
    ILogger<AuctionExpirationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.ScanIntervalSeconds));
        using var timer = new PeriodicTimer(interval);
        logger.LogInformation("AuctionExpirationWorker started (interval {Interval}s)", interval.TotalSeconds);

        try
        {
            do
            {
                try
                {
                    await ScanAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Auction expiration scan failed");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    private async Task ScanAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AuctionService>();

        var expiredIds = await service.GetExpiredAuctionIdsAsync(ct);
        foreach (var id in expiredIds)
        {
            // EndAuctionAsync: Status = Ended + SaveChanges (xmin concurrency) + publish AuctionEndedEvent
            var result = await service.EndAuctionAsync(id, "Scheduler", ct);
            if (result.Success)
                logger.LogInformation("Auction {AuctionId} expired -> Ended. Winner: {Winner}",
                    id, result.Value?.HighestBidder ?? "(none)");
        }
    }
}
