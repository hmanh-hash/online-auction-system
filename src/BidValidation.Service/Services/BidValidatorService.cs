using Auction.Contracts.Protos;
using BidValidation.Service.Validation;
using Grpc.Core;

namespace BidValidation.Service.Services;

/// <summary>Triển khai gRPC service BidValidator (sinh từ bid_validation.proto).</summary>
public sealed class BidValidatorService(ILogger<BidValidatorService> logger) : BidValidator.BidValidatorBase
{
    public override Task<ValidateBidResponse> ValidateBid(ValidateBidRequest request, ServerCallContext context)
    {
        var outcome = BidRules.Validate(request, DateTime.UtcNow);

        if (outcome.IsValid)
            logger.LogInformation("VALID bid {Amount} by '{Bidder}' on auction {AuctionId}",
                (decimal)request.BidAmount, request.BidderName, request.AuctionId);
        else
            logger.LogInformation("REJECTED bid {Amount} by '{Bidder}' on auction {AuctionId}: {Reason}",
                (decimal)request.BidAmount, request.BidderName, request.AuctionId, outcome.Reason);

        return Task.FromResult(new ValidateBidResponse
        {
            IsValid = outcome.IsValid,
            Reason = outcome.Reason
        });
    }
}
