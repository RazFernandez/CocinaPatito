using MichiPey.Domain.Common;
using MichiPey.Domain.Splitting;

namespace MichiPey.Domain.Tests;

public sealed class SplitCalculatorTests
{
    [Theory]
    [InlineData("100.00", 3, new[] { "33.34", "33.33", "33.33" })]
    [InlineData("100.02", 4, new[] { "25.01", "25.01", "25.00", "25.00" })]
    [InlineData("1000.00", 3, new[] { "333.34", "333.33", "333.33" })]
    [InlineData("0.01", 1, new[] { "0.01" })]
    [InlineData("50.00", 5, new[] { "10.00", "10.00", "10.00", "10.00", "10.00" })]
    [InlineData("120.05", 6, new[] { "20.01", "20.01", "20.01", "20.01", "20.01", "20.00" })]
    public void Equal_gives_leftover_cents_one_by_one_from_position_1(string total, int count, string[] expected)
    {
        var shares = SplitCalculator.Equal(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), count);

        shares.ShouldBe(expected.Select(e => decimal.Parse(e, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Equal_always_adds_up_and_differs_by_at_most_one_cent()
    {
        for (var count = 1; count <= SplitPolicy.MaxParticipants; count++)
        {
            var minimumTotal = SplitPolicy.MinimumShare(count) * count;
            for (var cents = 0; cents < 250; cents++)
            {
                var total = minimumTotal + (cents * 0.37m) - ((cents * 0.37m) % 0.01m);
                var shares = SplitCalculator.Equal(total, count);

                shares.Sum().ShouldBe(total);
                (shares.Max() - shares.Min()).ShouldBeLessThanOrEqualTo(0.01m);
                shares.ShouldBe(shares.OrderByDescending(s => s).ToList(), customMessage: "larger shares come first");
                shares.ShouldAllBe(s => s >= SplitPolicy.MinimumShare(count));
            }
        }
    }

    [Theory]
    [InlineData("100.00", 7)]   // 14.28 < 20.00
    [InlineData("19.99", 2)]    // 9.99 < 10.00
    [InlineData("119.99", 6)]   // 19.99 < 20.00
    public void Equal_rejects_shares_below_the_minimum_for_the_group_size(string total, int count)
    {
        var ex = Should.Throw<DomainException>(() => SplitCalculator.Equal(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), count));

        ex.Code.ShouldBe(DomainErrors.ShareBelowMinimum);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    [InlineData(-1)]
    public void Equal_rejects_invalid_participant_counts(int count)
    {
        Should.Throw<DomainException>(() => SplitCalculator.Equal(1000m, count)).Code.ShouldBe(DomainErrors.InvalidParticipantCount);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("10.005")]
    public void Equal_rejects_invalid_totals(string total)
    {
        Should.Throw<DomainException>(() => SplitCalculator.Equal(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture), 1))
            .Code.ShouldBe(DomainErrors.InvalidAmount);
    }

    [Fact]
    public void Custom_accepts_amounts_that_add_up_to_the_total()
    {
        SplitCalculator.Custom(100m, [60m, 40m]).ShouldBe([60m, 40m]);
    }

    [Fact]
    public void Custom_rejects_amounts_that_do_not_add_up()
    {
        Should.Throw<DomainException>(() => SplitCalculator.Custom(100m, [60m, 30m])).Code.ShouldBe(DomainErrors.SharesDoNotMatchTotal);
    }

    [Fact]
    public void Custom_rejects_a_share_below_the_minimum()
    {
        Should.Throw<DomainException>(() => SplitCalculator.Custom(100m, [91m, 9m])).Code.ShouldBe(DomainErrors.ShareBelowMinimum);
    }

    [Fact]
    public void Custom_rejects_amounts_with_more_than_two_decimals()
    {
        Should.Throw<DomainException>(() => SplitCalculator.Custom(100m, [50.005m, 49.995m])).Code.ShouldBe(DomainErrors.InvalidAmount);
    }

    [Theory]
    [InlineData(1, "0.01")]
    [InlineData(2, "10.00")]
    [InlineData(5, "10.00")]
    [InlineData(6, "20.00")]
    [InlineData(20, "20.00")]
    public void Minimum_share_depends_on_group_size(int count, string expected)
    {
        SplitPolicy.MinimumShare(count).ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }
}
