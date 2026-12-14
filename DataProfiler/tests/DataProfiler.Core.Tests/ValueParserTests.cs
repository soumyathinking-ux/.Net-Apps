using DataProfiler.Core.Values;

namespace DataProfiler.Core.Tests;

public class ValueParserTests
{
    [Theory]
    [InlineData("₹1,23,45,678", 12345678)]
    [InlineData("Rs. 2,50,000", 250000)]
    [InlineData("$1,234.50", 1234.5)]
    [InlineData("1,234,567", 1234567)]
    [InlineData("(500)", -500)]
    [InlineData("-42.75", -42.75)]
    [InlineData("12.5%", 12.5)]
    [InlineData("  7 ", 7)]
    public void Parses_numbers_in_common_business_formats(string text, double expected)
    {
        Assert.True(ValueParser.TryParseNumber(text, out var value));
        Assert.Equal(expected, value, 6);
    }

    [Fact]
    public void Reports_currency_and_indian_grouping()
    {
        Assert.True(ValueParser.TryParseNumber("₹1,23,456", out _, out var hints, out var currency));
        Assert.Equal("₹", currency);
        Assert.True(hints.HasFlag(NumberHints.IndianGrouping));
        Assert.True(hints.HasFlag(NumberHints.Currency));
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("twelve thousand")]
    [InlineData("12-ab")]
    [InlineData("")]
    public void Rejects_text_that_is_not_a_number(string text) =>
        Assert.False(ValueParser.TryParseNumber(text, out _));

    [Theory]
    [InlineData("N/A")]
    [InlineData("na")]
    [InlineData("-")]
    [InlineData("NULL")]
    [InlineData("TBC")]
    public void Recognises_placeholders_for_missing_values(string text)
    {
        Assert.True(ValueParser.IsPlaceholder(text));
        Assert.True(ValueParser.IsMissing(text));
    }

    [Fact]
    public void Blank_and_whitespace_are_missing()
    {
        Assert.True(ValueParser.IsMissing(null));
        Assert.True(ValueParser.IsMissing("   "));
        Assert.False(ValueParser.IsMissing("0"));
    }

    [Theory]
    [InlineData("Yes", true)]
    [InlineData("no", false)]
    [InlineData("TRUE", true)]
    [InlineData("f", false)]
    public void Parses_booleans(string text, bool expected)
    {
        Assert.True(ValueParser.TryParseBool(text, out var b));
        Assert.Equal(expected, b);
    }
}

public class DateValueParserTests
{
    [Fact]
    public void Parses_iso_dates_in_any_order_setting()
    {
        Assert.True(DateValueParser.TryParse("2026-03-04", DateOrder.MonthFirst, out var d));
        Assert.Equal(new DateTime(2026, 3, 4), d);
    }

    [Fact]
    public void Day_first_and_month_first_read_the_same_text_differently()
    {
        Assert.True(DateValueParser.TryParse("03/04/2026", DateOrder.DayFirst, out var dayFirst));
        Assert.True(DateValueParser.TryParse("03/04/2026", DateOrder.MonthFirst, out var monthFirst));
        Assert.Equal(new DateTime(2026, 4, 3), dayFirst);
        Assert.Equal(new DateTime(2026, 3, 4), monthFirst);
    }

    [Fact]
    public void Plain_numbers_are_not_dates()
    {
        Assert.False(DateValueParser.TryParse("12345", DateOrder.Auto, out _));
        Assert.False(DateValueParser.TryParse("3.5", DateOrder.Auto, out _));
    }

    [Fact]
    public void Named_months_parse()
    {
        Assert.True(DateValueParser.TryParse("14-Dec-2026", DateOrder.Auto, out var d));
        Assert.Equal(new DateTime(2026, 12, 14), d);
    }

    [Fact]
    public void Detects_indian_day_first_order_from_evidence()
    {
        var values = new object?[] { "25/03/2026", "04/05/2026", "13/01/2026", "02/02/2026" };
        var detection = DateValueParser.DetectOrder(values);
        Assert.Equal(DateOrder.DayFirst, detection.Order);
        Assert.False(detection.Mixed);
    }

    [Fact]
    public void Detects_us_month_first_order_from_evidence()
    {
        var detection = DateValueParser.DetectOrder(new object?[] { "03/25/2026", "11/30/2026", "01/02/2026" });
        Assert.Equal(DateOrder.MonthFirst, detection.Order);
    }

    [Fact]
    public void Flags_a_column_that_mixes_both_orders()
    {
        var detection = DateValueParser.DetectOrder(new object?[] { "25/03/2026", "03/25/2026", "01/02/2026" });
        Assert.True(detection.Mixed);
    }

    [Fact]
    public void Flags_dates_that_cannot_prove_their_order()
    {
        var detection = DateValueParser.DetectOrder(new object?[] { "01/02/2026", "03/04/2026", "05/06/2026" });
        Assert.True(detection.Ambiguous);
        Assert.True(detection.HasNumericDates);
    }
}

public class NumberFormatTests
{
    [Theory]
    [InlineData(12345678, "₹", "₹1.23Cr")]
    [InlineData(250000, "₹", "₹2.5L")]
    [InlineData(1_500_000, "$", "$1.5M")]
    [InlineData(2_300, null, "2,300")]
    public void Short_uses_lakh_and_crore_for_rupees(double value, string? currency, string expected) =>
        Assert.Equal(expected, NumberFormat.Short(value, currency));

    [Fact]
    public void Full_uses_indian_grouping_for_rupees() =>
        Assert.Equal("₹1,23,45,678", NumberFormat.Full(12345678, "₹"));

    [Fact]
    public void Pct_trims_trailing_zeros() => Assert.Equal("25%", NumberFormat.Pct(0.25));
}
