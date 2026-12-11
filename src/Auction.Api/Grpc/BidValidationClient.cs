using Auction.Api.Entities;
using Auction.Contracts.Protos;
using Google.Protobuf.WellKnownTypes;

namespace Auction.Api.Grpc;

public sealed record BidValidationResult(bool IsValid, string Reason);

/// <summary>Wrapper quanh gRPC client sinh tự động từ bid_validation.proto.</summary>
public sealed class BidValidationClient(BidValidator.BidValidatorClient client)
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    public async Task<BidValidationResult> ValidateAsync(
        AuctionItem auction, string? bidderName, decimal amount, CancellationToken ct)
    {
        var request = new ValidateBidRequest
        {
            AuctionId = auction.Id.ToString(),
            BidderName = bidderName ?? string.Empty,
            BidAmount = amount,
            CurrentPrice = auction.CurrentPrice,
            EndTimeUtc = Timestamp.FromDateTime(DateTime.SpecifyKind(auction.EndTime, DateTimeKind.Utc)),
            Status = auction.Status.ToString()
            // MinStepPrice bỏ trống => BidValidation.Service áp dụng bước giá tối thiểu = 1
        };

        var response = await client.ValidateBidAsync(request, deadline: DateTime.UtcNow.Add(Deadline), cancellationToken: ct);
        return new BidValidationResult(response.IsValid, response.Reason);
    }
}
