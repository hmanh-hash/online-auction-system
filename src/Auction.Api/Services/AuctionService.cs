using Auction.Api.Data;
using Auction.Api.Entities;
using Auction.Api.Grpc;
using Auction.Api.Messaging;
using Auction.Api.Models;
using Auction.Contracts.Events;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;

namespace Auction.Api.Services;

public sealed class AuctionService(
    AuctionDbContext db,
    BidValidationClient validator,
    IRabbitMqPublisher publisher,
    ILogger<AuctionService> logger)
{
    /// <summary>Bước giá tối thiểu (khớp với luật của BidValidation.Service).</summary>
    public const decimal MinIncrement = 1m;
    private const int MaxConcurrencyRetries = 5;

    // ----------------------------------------------------------------- Queries

    public async Task<List<AuctionDto>> GetAllAsync(AuctionStatus? status, CancellationToken ct)
    {
        var query = db.Auctions.AsNoTracking();
        if (status is not null) query = query.Where(a => a.Status == status);
        return await Project(query.OrderByDescending(a => a.StartTime)).ToListAsync(ct);
    }

    public Task<AuctionDto?> GetByIdAsync(Guid id, CancellationToken ct) =>
        Project(db.Auctions.AsNoTracking().Where(a => a.Id == id)).FirstOrDefaultAsync(ct);

    public async Task<AuctionStatsDto> GetStatsAsync(CancellationToken ct)
    {
        var active = await db.Auctions.CountAsync(a => a.Status == AuctionStatus.Active, ct);
        var ended = await db.Auctions.CountAsync(a => a.Status == AuctionStatus.Ended, ct);
        var totalBids = await db.BidHistories.CountAsync(ct);
        var highestBid = totalBids > 0 ? await db.BidHistories.MaxAsync(b => b.Amount, ct) : 0m;
        return new AuctionStatsDto(active + ended, active, ended, totalBids, highestBid);
    }

    public async Task<OperationResult<List<BidDto>>> GetBidsAsync(Guid auctionId, CancellationToken ct)
    {
        if (!await db.Auctions.AnyAsync(a => a.Id == auctionId, ct))
            return OperationResult<List<BidDto>>.NotFound(auctionId);

        var bids = await db.BidHistories.AsNoTracking()
            .Where(b => b.AuctionId == auctionId)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new BidDto(b.Id, b.AuctionId, b.BidderName, b.Amount, b.CreatedAt))
            .ToListAsync(ct);
        return OperationResult<List<BidDto>>.Ok(bids);
    }

    private static IQueryable<AuctionDto> Project(IQueryable<AuctionItem> query) => query.Select(a => new AuctionDto
    {
        Id = a.Id,
        ProductName = a.ProductName,
        Description = a.Description,
        StartingPrice = a.StartingPrice,
        CurrentPrice = a.CurrentPrice,
        HighestBidder = a.HighestBidder,
        StartTime = a.StartTime,
        EndTime = a.EndTime,
        Status = a.Status,
        WinnerId = a.Status == AuctionStatus.Ended ? a.HighestBidder : null,
        MinNextBid = a.CurrentPrice + MinIncrement,
        TotalBids = a.BidHistories.Count
    });

    // ----------------------------------------------------------------- Commands

    /// <summary>Tạo phiên mới: CurrentPrice = StartingPrice, Status = Active.</summary>
    public async Task<AuctionDto> CreateAsync(CreateAuctionRequest request, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var auction = new AuctionItem
        {
            Id = Guid.NewGuid(),
            ProductName = request.ProductName.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            StartingPrice = request.StartingPrice,
            CurrentPrice = request.StartingPrice,
            HighestBidder = null,
            StartTime = (request.StartTime ?? now).ToUtc(),
            EndTime = request.EndTime!.Value.ToUtc(),
            Status = AuctionStatus.Active
        };

        db.Auctions.Add(auction);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Created auction {AuctionId} '{Product}'", auction.Id, auction.ProductName);

        var dto = (await GetByIdAsync(auction.Id, ct))!;
        await PublishSafeAsync(new AuctionCreatedEvent
        {
            Id = dto.Id,
            ProductName = dto.ProductName,
            Description = dto.Description,
            StartingPrice = dto.StartingPrice,
            CurrentPrice = dto.CurrentPrice,
            MinStepPrice = MinIncrement,
            MinNextBid = dto.MinNextBid,
            StartTime = dto.StartTime,
            EndTime = dto.EndTime,
            Status = dto.Status.ToString(),
            TotalBids = 0,
            CreatedAt = now,
            OccurredAt = now
        }, ct);

        return dto;
    }

    /// <summary>
    /// Đặt giá: gRPC validate -> cập nhật CurrentPrice/HighestBidder + insert BidHistory trong cùng transaction
    /// với Optimistic Concurrency (xmin). Nếu xung đột thì reload & validate lại (tối đa 5 lần).
    /// </summary>
    public async Task<OperationResult<PlaceBidResponse>> PlaceBidAsync(Guid auctionId, PlaceBidRequest request, CancellationToken ct)
    {
        var bidderName = request.BidderName?.Trim();
        var amount = request.Amount ?? 0m;

        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var auction = await db.Auctions.FirstOrDefaultAsync(a => a.Id == auctionId, ct);
            if (auction is null) return OperationResult<PlaceBidResponse>.NotFound(auctionId);

            BidValidationResult validation;
            try
            {
                validation = await validator.ValidateAsync(auction, bidderName, amount, ct);
            }
            catch (RpcException ex)
            {
                logger.LogError(ex, "BidValidation.Service unavailable");
                return OperationResult<PlaceBidResponse>.Fail(StatusCodes.Status503ServiceUnavailable,
                    "BID_VALIDATION_UNAVAILABLE", $"Dịch vụ kiểm tra giá không khả dụng: {ex.Status.Detail}");
            }

            if (!validation.IsValid)
            {
                return OperationResult<PlaceBidResponse>.Fail(StatusCodes.Status400BadRequest,
                    "BID_REJECTED", validation.Reason, auction.CurrentPrice + MinIncrement);
            }

            var now = DateTime.UtcNow;
            var previousPrice = auction.CurrentPrice;
            auction.CurrentPrice = amount;
            auction.HighestBidder = bidderName;

            var bidId = Guid.NewGuid();

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                logger.LogWarning("Concurrency conflict on auction {AuctionId} (attempt {Attempt}) - retrying", auctionId, attempt);
                db.ChangeTracker.Clear();
                continue;
            }

            // Lưu vết lịch sử trả giá bất đồng bộ do Auction.AuditWorker đảm nhận qua RabbitMQ
            var totalBids = await db.BidHistories.CountAsync(b => b.AuctionId == auctionId, ct) + 1;
            var minNextBid = amount + MinIncrement;

            await PublishSafeAsync(new BidAcceptedEvent(
                auctionId,
                auction.ProductName,
                bidderName!,
                amount,
                now)
            {
                BidId = bidId,
                PreviousPrice = previousPrice,
                MinNextBid = minNextBid,
                TotalBids = totalBids
            }, ct);

            var dto = new BidDto(bidId, auctionId, bidderName!, amount, now);
            return OperationResult<PlaceBidResponse>.Ok(new PlaceBidResponse(dto, amount, minNextBid), StatusCodes.Status201Created);
        }

        return OperationResult<PlaceBidResponse>.Fail(StatusCodes.Status409Conflict, "CONCURRENCY_CONFLICT",
            "Có quá nhiều lượt trả giá đồng thời, vui lòng thử lại.");
    }

    /// <summary>Kết thúc phiên: người trả giá cao nhất (HighestBidder) là người thắng, phát AuctionEnded.</summary>
    public async Task<OperationResult<AuctionDto>> EndAuctionAsync(Guid auctionId, string endedBy, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxConcurrencyRetries; attempt++)
        {
            var auction = await db.Auctions.FirstOrDefaultAsync(a => a.Id == auctionId, ct);
            if (auction is null) return OperationResult<AuctionDto>.NotFound(auctionId);
            if (auction.Status == AuctionStatus.Ended)
                return OperationResult<AuctionDto>.Fail(StatusCodes.Status409Conflict, "AUCTION_ALREADY_ENDED", "Phiên đấu giá đã kết thúc trước đó.");

            var now = DateTime.UtcNow;
            auction.Status = AuctionStatus.Ended;
            if (auction.EndTime > now) auction.EndTime = now; // kết thúc sớm (thủ công)

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                logger.LogWarning("Concurrency conflict while ending auction {AuctionId} (attempt {Attempt})", auctionId, attempt);
                db.ChangeTracker.Clear();
                continue;
            }

            var totalBids = await db.BidHistories.CountAsync(b => b.AuctionId == auctionId, ct);
            logger.LogInformation("Auction {AuctionId} ended by {EndedBy}. Winner: {Winner} @ {Price}",
                auctionId, endedBy, auction.HighestBidder ?? "(none)", auction.CurrentPrice);

            await PublishSafeAsync(new AuctionEndedEvent
            {
                AuctionId = auctionId,
                ProductName = auction.ProductName,
                WinnerId = auction.HighestBidder,
                FinalPrice = auction.CurrentPrice,
                TotalBids = totalBids,
                EndedAt = auction.EndTime,
                EndedBy = endedBy,
                OccurredAt = now
            }, ct);

            return OperationResult<AuctionDto>.Ok((await GetByIdAsync(auctionId, ct))!);
        }

        return OperationResult<AuctionDto>.Fail(StatusCodes.Status409Conflict, "CONCURRENCY_CONFLICT",
            "Không thể kết thúc phiên do xung đột đồng thời, vui lòng thử lại.");
    }

    public Task<List<Guid>> GetExpiredAuctionIdsAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return db.Auctions
            .Where(a => a.Status == AuctionStatus.Active && a.EndTime <= now)
            .Select(a => a.Id)
            .ToListAsync(ct);
    }

    private async Task PublishSafeAsync<T>(T @event, CancellationToken ct) where T : class
    {
        try
        {
            await publisher.PublishAsync(@event, ct);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to publish {EventType}", typeof(T).Name);
        }
    }
}
