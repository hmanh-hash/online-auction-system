using Auction.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace Auction.Api.Data;

public class AuctionDbContext(DbContextOptions<AuctionDbContext> options) : DbContext(options)
{
    public DbSet<AuctionItem> Auctions => Set<AuctionItem>();
    public DbSet<BidHistory> BidHistories => Set<BidHistory>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuctionItem>(e =>
        {
            e.ToTable("Auctions");
            e.HasKey(x => x.Id);
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            e.Property(x => x.StartingPrice).HasPrecision(18, 2);
            e.Property(x => x.CurrentPrice).HasPrecision(18, 2);
            e.Property(x => x.HighestBidder).HasMaxLength(100);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);

            // Npgsql: uint + IsRowVersion() => cột hệ thống xmin
            e.Property(x => x.Version).IsRowVersion();

            e.HasIndex(x => new { x.Status, x.EndTime });

            e.HasMany(x => x.BidHistories)
             .WithOne(b => b.Auction)
             .HasForeignKey(b => b.AuctionId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BidHistory>(e =>
        {
            e.ToTable("BidHistories");
            e.HasKey(x => x.Id);
            e.Property(x => x.BidderName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.HasIndex(x => new { x.AuctionId, x.CreatedAt });
        });
    }
}
