using Auction.Contracts.Protos;
using BidValidation.Service.Validation;
using Google.Protobuf.WellKnownTypes;
using Xunit;

namespace BidValidation.Tests;

public class BidRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    private static ValidateBidRequest CreateValidRequest(
        bool hasBids = false,
        decimal startingPrice = 1_000_000m,
        decimal currentPrice = 1_000_000m,
        decimal minStepPrice = 100_000m,
        decimal amount = 1_000_000m,
        string bidderName = "Alice",
        string highestBidder = "",
        AuctionStatus status = AuctionStatus.Active,
        DateTime? startTime = null,
        DateTime? endTime = null) => new()
    {
        AuctionId = Guid.NewGuid().ToString(),
        Status = status,
        StartTime = Timestamp.FromDateTime(startTime ?? Now.AddMinutes(-10)),
        EndTime = Timestamp.FromDateTime(endTime ?? Now.AddMinutes(30)),
        StartingPrice = startingPrice,
        CurrentPrice = currentPrice,
        MinStepPrice = minStepPrice,
        HasBids = hasBids,
        CurrentHighestBidder = highestBidder,
        BidderName = bidderName,
        Amount = amount
    };

    [Fact]
    public void FirstBid_EqualToStartingPrice_IsValid()
    {
        var req = CreateValidRequest(hasBids: false, startingPrice: 1_000_000m, amount: 1_000_000m);

        var result = BidRules.Validate(req, Now);

        Assert.True(result.IsValid);
        Assert.Equal(string.Empty, result.ErrorCode);
        Assert.Equal(1_000_000m, result.MinAcceptableAmount);
    }

    [Fact]
    public void SubsequentBid_EqualToCurrentPlusStep_IsValid()
    {
        var req = CreateValidRequest(
            hasBids: true,
            currentPrice: 1_200_000m,
            minStepPrice: 100_000m,
            amount: 1_300_000m,
            bidderName: "Bob",
            highestBidder: "Alice");

        var result = BidRules.Validate(req, Now);

        Assert.True(result.IsValid);
        Assert.Equal(1_300_000m, result.MinAcceptableAmount);
    }

    [Fact]
    public void SubsequentBid_BelowCurrentPlusStep_ReturnsAmountTooLow()
    {
        var req = CreateValidRequest(
            hasBids: true,
            currentPrice: 1_200_000m,
            minStepPrice: 100_000m,
            amount: 1_250_000m,
            bidderName: "Bob",
            highestBidder: "Alice");

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("AMOUNT_TOO_LOW", result.ErrorCode);
        Assert.Equal(1_300_000m, result.MinAcceptableAmount);
    }

    [Fact]
    public void SameHighestBidder_CaseInsensitive_ReturnsAlreadyHighestBidder()
    {
        var req = CreateValidRequest(
            hasBids: true,
            currentPrice: 1_000_000m,
            minStepPrice: 100_000m,
            amount: 1_500_000m,
            bidderName: "  alice ",
            highestBidder: "Alice");

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("ALREADY_HIGHEST_BIDDER", result.ErrorCode);
    }

    [Fact]
    public void EndedAuction_ReturnsAuctionEnded()
    {
        var req = CreateValidRequest(status: AuctionStatus.Ended);

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("AUCTION_ENDED", result.ErrorCode);
    }

    [Fact]
    public void AuctionNotStartedYet_ReturnsAuctionNotStarted()
    {
        var req = CreateValidRequest(status: AuctionStatus.Pending, startTime: Now.AddMinutes(5));

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("AUCTION_NOT_STARTED", result.ErrorCode);
    }

    [Fact]
    public void AuctionExpired_ReturnsAuctionExpired()
    {
        var req = CreateValidRequest(endTime: Now.AddSeconds(-1));

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("AUCTION_EXPIRED", result.ErrorCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyBidderName_ReturnsInvalidBidder(string bidderName)
    {
        var req = CreateValidRequest(bidderName: bidderName);

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("INVALID_BIDDER", result.ErrorCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50000)]
    [InlineData(1000000.123)]
    public void InvalidAmount_ReturnsInvalidAmount(decimal amount)
    {
        var req = CreateValidRequest(amount: amount);

        var result = BidRules.Validate(req, Now);

        Assert.False(result.IsValid);
        Assert.Equal("INVALID_AMOUNT", result.ErrorCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25000000)]
    [InlineData(123456.78)]
    [InlineData(-99.25)]
    public void DecimalValue_RoundTripConversion_PreservesPrecision(decimal value)
    {
        DecimalValue proto = value;
        decimal back = proto;

        Assert.Equal(value, back);
    }
}
