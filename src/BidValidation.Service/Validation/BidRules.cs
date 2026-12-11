using System.Globalization;
using Auction.Contracts.Protos;

namespace BidValidation.Service.Validation;

public sealed record BidValidationOutcome(bool IsValid, string Reason)
{
    public static BidValidationOutcome Valid() => new(true, "Hợp lệ");
    public static BidValidationOutcome Invalid(string reason) => new(false, reason);
}

/// <summary>Luật nghiệp vụ kiểm tra một lượt trả giá (pure function - dễ unit test).</summary>
public static class BidRules
{
    public const string ActiveStatus = "Active";
    public const decimal MinimumStep = 1m;
    public const int MaxBidderNameLength = 50;

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static string M(decimal v) => v.ToString("#,##0.##", Vi);

    public static BidValidationOutcome Validate(ValidateBidRequest r, DateTime nowUtc)
    {
        // 1. Người trả giá không được để trống
        var bidder = r.BidderName?.Trim() ?? string.Empty;
        if (bidder.Length == 0)
            return BidValidationOutcome.Invalid("Tên người trả giá (bidder_name) không được để trống.");
        if (bidder.Length > MaxBidderNameLength)
            return BidValidationOutcome.Invalid($"Tên người trả giá tối đa {MaxBidderNameLength} ký tự.");

        // 2. Trạng thái phải là "Active"
        if (!string.Equals(r.Status, ActiveStatus, StringComparison.Ordinal))
            return BidValidationOutcome.Invalid(
                $"Phiên đấu giá không ở trạng thái Active (trạng thái hiện tại: '{(string.IsNullOrWhiteSpace(r.Status) ? "(trống)" : r.Status)}').");

        // 3. Thời gian hiện tại (UTC) phải nhỏ hơn end_time_utc
        if (r.EndTimeUtc is null)
            return BidValidationOutcome.Invalid("Thiếu thời gian kết thúc phiên (end_time_utc).");
        var endUtc = r.EndTimeUtc.ToDateTime();
        if (nowUtc >= endUtc)
            return BidValidationOutcome.Invalid(
                $"Phiên đấu giá đã hết thời gian (kết thúc lúc {endUtc:yyyy-MM-dd HH:mm:ss} UTC, hiện tại {nowUtc:yyyy-MM-dd HH:mm:ss} UTC).");

        // 4. bid_amount > current_price và chênh lệch >= bước giá tối thiểu (>= 1)
        decimal amount = r.BidAmount;
        decimal current = r.CurrentPrice;
        decimal step = Math.Max((decimal)r.MinStepPrice, MinimumStep);

        if (r.BidAmount is null || amount <= 0)
            return BidValidationOutcome.Invalid("Giá đặt (bid_amount) phải lớn hơn 0.");
        if (decimal.Round(amount, 2) != amount)
            return BidValidationOutcome.Invalid("Giá đặt chỉ được tối đa 2 chữ số thập phân.");
        if (amount <= current)
            return BidValidationOutcome.Invalid(
                $"Giá đặt ({M(amount)}) phải lớn hơn giá hiện tại ({M(current)}).");
        if (amount - current < step)
            return BidValidationOutcome.Invalid(
                $"Bước giá không đủ: cần tăng tối thiểu {M(step)} so với giá hiện tại ({M(current)}), tức giá đặt phải ≥ {M(current + step)}.");

        return BidValidationOutcome.Valid();
    }
}
