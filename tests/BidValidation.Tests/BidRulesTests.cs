using Auction.Contracts.Protos;
using BidValidation.Service.Validation;
using Google.Protobuf.WellKnownTypes;
using Xunit;

namespace BidValidation.Tests;

public class BidRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);

    private static ValidateBidRequest Request(
        string bidderName = "Alice",
        decimal bidAmount = 1_100_000m,
        decimal currentPrice = 1_000_000m,
        DateTime? endTimeUtc = null,
        string status = "Active",
        decimal minStepPrice = 0m) => new()
    {
        AuctionId = Guid.NewGuid().ToString(),
        BidderName = bidderName,
        BidAmount = bidAmount,
        CurrentPrice = currentPrice,
        EndTimeUtc = Timestamp.FromDateTime(endTimeUtc ?? Now.AddMinutes(30)),
        Status = status,
        MinStepPrice = minStepPrice
    };

    [Fact]
    public void ValidBid_ReturnsValid()
    {
        var result = BidRules.Validate(Request(), Now);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Ended")]
    [InlineData("active")]
    [InlineData("")]
    public void StatusNotActive_IsRejected(string status)
    {
        var result = BidRules.Validate(Request(status: status), Now);

        Assert.False(result.IsValid);
        Assert.Contains("Active", result.Reason);
    }

    [Fact]
    public void NowAfterOrEqualEndTime_IsRejected()
    {
        var result = BidRules.Validate(Request(endTimeUtc: Now), Now);

        Assert.False(result.IsValid);
        Assert.Contains("hết thời gian", result.Reason);
    }

    [Theory]
    [InlineData(1_000_000)]
    [InlineData(999_999)]
    public void BidNotGreaterThanCurrentPrice_IsRejected(decimal bid)
    {
        var result = BidRules.Validate(Request(bidAmount: bid, currentPrice: 1_000_000m), Now);

        Assert.False(result.IsValid);
        Assert.Contains("lớn hơn giá hiện tại", result.Reason);
    }

    [Fact]
    public void IncrementBelowOne_IsRejected()
    {
        var result = BidRules.Validate(Request(bidAmount: 100.50m, currentPrice: 100m), Now);

        Assert.False(result.IsValid);
        Assert.Contains("Bước giá", result.Reason);
    }

    [Fact]
    public void IncrementExactlyOne_IsValid()
    {
        var result = BidRules.Validate(Request(bidAmount: 101m, currentPrice: 100m), Now);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void IncrementBelowConfiguredStep_IsRejected()
    {
        var result = BidRules.Validate(Request(bidAmount: 1_050_000m, currentPrice: 1_000_000m, minStepPrice: 100_000m), Now);

        Assert.False(result.IsValid);
        Assert.Contains("1.100.000", result.Reason);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyBidderName_IsRejected(string name)
    {
        var result = BidRules.Validate(Request(bidderName: name), Now);

        Assert.False(result.IsValid);
        Assert.Contains("bidder_name", result.Reason);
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
