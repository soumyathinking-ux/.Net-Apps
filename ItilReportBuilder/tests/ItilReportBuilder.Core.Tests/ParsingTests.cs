using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Tests;

public class DateParserTests
{
    [Theory]
    [InlineData("31/12/2026 14:05", DateOrder.DayFirst, 2026, 12, 31, 14, 5)]
    [InlineData("12/31/2026 2:05 PM", DateOrder.MonthFirst, 2026, 12, 31, 14, 5)]
    [InlineData("2026-03-02 10:00", DateOrder.Auto, 2026, 3, 2, 10, 0)]
    [InlineData("2026-03-02T10:00:00", DateOrder.Auto, 2026, 3, 2, 10, 0)]
    [InlineData("02/03/2026", DateOrder.DayFirst, 2026, 3, 2, 0, 0)]
    [InlineData("02/03/2026", DateOrder.MonthFirst, 2026, 2, 3, 0, 0)]
    public void Parses_common_formats(string text, DateOrder order, int y, int mo, int d, int h, int mi)
    {
        Assert.True(DateParser.TryParse(text, order, out var result));
        Assert.Equal(new DateTime(y, mo, d, h, mi, 0), result);
    }

    [Fact]
    public void Keeps_wall_clock_time_when_an_offset_is_given()
    {
        Assert.True(DateParser.TryParse("2026-03-02T10:00:00+05:30", DateOrder.Auto, out var result));
        Assert.Equal(new DateTime(2026, 3, 2, 10, 0, 0), result);
    }

    [Fact]
    public void Reads_excel_serial_numbers()
    {
        Assert.True(DateParser.TryParse(46083.5, DateOrder.Auto, out var result));
        Assert.Equal(DateTime.FromOADate(46083.5), result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a date")]
    [InlineData("32/13/2026")]
    public void Rejects_rubbish(string text) => Assert.False(DateParser.TryParse(text, DateOrder.Auto, out _));

    [Fact]
    public void Detects_day_first_from_a_day_above_twelve()
    {
        var d = DateParser.DetectOrder(["02/03/2026 10:00", "13/03/2026 11:00"]);
        Assert.Equal(DateOrder.DayFirst, d.Order);
        Assert.False(d.Ambiguous);
    }

    [Fact]
    public void Detects_month_first_from_a_middle_number_above_twelve()
    {
        var d = DateParser.DetectOrder(["03/02/2026", "03/25/2026"]);
        Assert.Equal(DateOrder.MonthFirst, d.Order);
    }

    [Fact]
    public void Flags_ambiguous_dates()
    {
        var d = DateParser.DetectOrder(["01/02/2026", "03/04/2026"]);
        Assert.True(d.Ambiguous);
        Assert.True(d.HasNumericDates);
    }
}

public class ValueParserTests
{
    [Theory]
    [InlineData("P1", Priority.P1)]
    [InlineData("1 - Critical", Priority.P1)]
    [InlineData("Sev 2", Priority.P2)]
    [InlineData("priority 3", Priority.P3)]
    [InlineData("Highest", Priority.P1)]
    [InlineData("High", Priority.P2)]
    [InlineData("Medium", Priority.P3)]
    [InlineData("Low", Priority.P4)]
    [InlineData("Lowest", Priority.P5)]
    [InlineData("4", Priority.P4)]
    [InlineData("P10", Priority.Unknown)]
    [InlineData("", Priority.Unknown)]
    [InlineData(null, Priority.Unknown)]
    public void Reads_priorities(string? text, Priority expected) => Assert.Equal(expected, ValueParsers.ParsePriority(text));

    [Theory]
    [InlineData("Resolved", TicketStatus.Resolved)]
    [InlineData("Closed", TicketStatus.Closed)]
    [InlineData("Done", TicketStatus.Closed)]
    [InlineData("In Progress", TicketStatus.Open)]
    [InlineData("New", TicketStatus.Open)]
    [InlineData("Pending vendor", TicketStatus.OnHold)]
    [InlineData("Awaiting customer", TicketStatus.OnHold)]
    [InlineData("Cancelled", TicketStatus.Cancelled)]
    [InlineData("Duplicate", TicketStatus.Cancelled)]
    public void Reads_statuses(string text, TicketStatus expected) => Assert.Equal(expected, ValueParsers.ParseStatus(text));

    [Theory]
    [InlineData("yes", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("No", false)]
    [InlineData("false", false)]
    [InlineData("", null)]
    public void Reads_flags(string text, bool? expected) => Assert.Equal(expected, ValueParsers.ParseFlag(text));
}

public class CsvReaderTests
{
    [Theory]
    [InlineData("a,b,c\n1,2,3", ",")]
    [InlineData("a;b;c\n1;2;3", ";")]
    [InlineData("a\tb\tc\n1\t2\t3", "\t")]
    [InlineData("a|b|c\n1|2|3", "|")]
    [InlineData("\"a;x\",b,c\n1,2,3", ",")]
    public void Detects_the_delimiter(string text, string expected) => Assert.Equal(expected, CsvTableReader.DetectDelimiter(text));

    [Fact]
    public void Reads_semicolon_files_with_quotes_and_skips_blank_lines()
    {
        var t = TestData.Csv("Number;Short description;Priority\nINC1;\"Printer; floor 2\";P3\n\n;;\nINC2;VPN;P2\n");
        Assert.Equal(["Number", "Short description", "Priority"], t.Headers);
        Assert.Equal(2, t.RowCount);
        Assert.Equal("Printer; floor 2", t.Cell(0, 1));
    }

    [Fact]
    public void Makes_duplicate_headers_unique()
    {
        var t = TestData.Csv("Date,Date,\n1,2,3");
        Assert.Equal(3, t.Headers.Distinct().Count());
    }

    [Fact]
    public void Treats_blank_cells_as_missing()
    {
        var t = TestData.Csv("a,b\n1,\n");
        Assert.Null(t.Cell(0, 1));
    }
}
