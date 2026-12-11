using Auction.AuditWorker.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auction.AuditWorker.Data;

/// <summary>DbContext kết nối PostgreSQL (auction_db), dùng chung cấu hình bảng BidHistories.</summary>
public class AuctionDbContext(DbContextOptions<AuctionDbContext> options) : DbContext(options)
{
    public DbSet<BidHistory> BidHistories => Set<BidHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BidHistory>(e =>
        {
            e.ToTable("BidHistories");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.BidderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => new { x.AuctionId, x.CreatedAt });
        });
    }
}
