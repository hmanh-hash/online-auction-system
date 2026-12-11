using Auction.Api.Entities;
using Auction.Api.Models;
using Auction.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Auction.Api.Controllers;

[ApiController]
[Route("auctions")]
[Produces("application/json")]
public sealed class AuctionsController(AuctionService service) : ControllerBase
{
    /// <summary>Tạo phiên đấu giá mới (CurrentPrice = StartingPrice, Status = Active).</summary>
    [HttpPost]
    [ProducesResponseType<AuctionDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuctionDto>> Create(CreateAuctionRequest request, CancellationToken ct)
    {
        var dto = await service.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = dto.Id }, dto);
    }

    /// <summary>Lấy danh sách tất cả phiên đấu giá (lọc tuỳ chọn theo status: Active | Ended).</summary>
    [HttpGet]
    [ProducesResponseType<List<AuctionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<List<AuctionDto>>> GetAll([FromQuery] AuctionStatus? status, CancellationToken ct)
        => Ok(await service.GetAllAsync(status, ct));

    /// <summary>Lấy chi tiết một phiên đấu giá theo Id (404 nếu không tồn tại).</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<AuctionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var dto = await service.GetByIdAsync(id, ct);
        return dto is null
            ? NotFound(new ApiError("AUCTION_NOT_FOUND", $"Không tìm thấy phiên đấu giá {id}."))
            : Ok(dto);
    }

    /// <summary>Thống kê tổng quan.</summary>
    [HttpGet("stats")]
    [ProducesResponseType<AuctionStatsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AuctionStatsDto>> GetStats(CancellationToken ct)
        => Ok(await service.GetStatsAsync(ct));

    /// <summary>Đặt giá mới (validate qua gRPC BidValidation.Service).</summary>
    [HttpPost("{id:guid}/bids")]
    [ProducesResponseType<PlaceBidResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiError>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ApiError>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ApiError>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> PlaceBid(Guid id, PlaceBidRequest request, CancellationToken ct)
        => ToActionResult(await service.PlaceBidAsync(id, request, ct));

    /// <summary>Lịch sử trả giá của phiên (mới nhất trước).</summary>
    [HttpGet("{id:guid}/bids")]
    [ProducesResponseType<List<BidDto>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetBids(Guid id, CancellationToken ct)
        => ToActionResult(await service.GetBidsAsync(id, ct));

    /// <summary>Kết thúc phiên đấu giá thủ công.</summary>
    [HttpPost("{id:guid}/end")]
    [ProducesResponseType<AuctionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiError>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> End(Guid id, CancellationToken ct)
        => ToActionResult(await service.EndAuctionAsync(id, "Manual", ct));

    private IActionResult ToActionResult<T>(OperationResult<T> result) =>
        result.Success
            ? StatusCode(result.StatusCode, result.Value)
            : StatusCode(result.StatusCode, result.Error);
}
