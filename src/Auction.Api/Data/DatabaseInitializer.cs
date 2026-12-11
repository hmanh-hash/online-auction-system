using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Auction.Api.Data;

public static class DatabaseInitializer
{
    /// <summary>
    /// Khởi tạo schema bằng <c>EnsureCreated()</c> khi ứng dụng khởi động (có retry chờ PostgreSQL).
    /// Lưu ý: <c>auction_db</c> được dùng chung với Auction.AuditWorker; nếu DB đã có bảng của service khác
    /// thì EnsureCreated sẽ bỏ qua, nên ta kiểm tra và tạo các bảng còn thiếu của AuctionDbContext.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, int maxAttempts = 15)
    {
        using var scope = services.CreateScope();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");
        var db = scope.ServiceProvider.GetRequiredService<AuctionDbContext>();

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var created = db.Database.EnsureCreated();

                if (!created && !await TableExistsAsync(db, "Auctions"))
                {
                    var creator = db.Database.GetService<IRelationalDatabaseCreator>();
                    await creator.CreateTablesAsync();
                    created = true;
                }

                logger.LogInformation(created
                    ? "Auction database schema created (Auctions, BidHistories)."
                    : "Auction database schema already exists.");
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger.LogWarning("Database not ready (attempt {Attempt}/{Max}): {Message}. Retrying in 3s...",
                    attempt, maxAttempts, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }

    private static async Task<bool> TableExistsAsync(AuctionDbContext db, string tableName)
    {
        var connection = db.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose) await connection.OpenAsync();
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT to_regclass('public.\"{tableName}\"') IS NOT NULL";
            return (bool)(await cmd.ExecuteScalarAsync())!;
        }
        finally
        {
            if (shouldClose) await connection.CloseAsync();
        }
    }
}
