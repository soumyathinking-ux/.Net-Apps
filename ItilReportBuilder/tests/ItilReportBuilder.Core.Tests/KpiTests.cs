using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Tests;

public class SlaClockTests
{
    private static readonly DateTime Fri16 = new(2026, 3, 6, 16, 0, 0);
    private static readonly DateTime Mon10 = new(2026, 3, 9, 10, 0, 0);

    [Fact]
    public void Counts_only_business_hours_across_a_weekend() =>
        Assert.Equal(2, new SlaClock(new BusinessHours()).Elapsed(Fri16, Mon10, twentyFourSeven: false).TotalHours, 6);

    [Fact]
    public void Skips_public_holidays()
    {
        var hours = new BusinessHours { Holidays = [new DateOnly(2026, 3, 9)] };
        Assert.Equal(1, new SlaClock(hours).Elapsed(Fri16, Mon10, false).TotalHours, 6);
    }

    [Fact]
    public void Counts_every_hour_for_24x7() =>
        Assert.Equal(66, new SlaClock(new BusinessHours()).Elapsed(Fri16, Mon10, true).TotalHours, 6);

    [Fact]
    public void Returns_zero_when_the_end_is_before_the_start() =>
        Assert.Equal(TimeSpan.Zero, new SlaClock(new BusinessHours()).Elapsed(Mon10, Fri16, false));

    [Fact]
    public void Ignores_time_outside_the_working_day()
    {
        var clock = new SlaClock(new BusinessHours());
        Assert.Equal(0, clock.Elapsed(new DateTime(2026, 3, 2, 18, 0, 0), new DateTime(2026, 3, 3, 8, 0, 0), false).TotalHours, 6);
    }
}

public class KpiCalculatorTests
{
    private static KpiReport HandCheckedReport(ReportSettings? settings = null)
    {
        var import = TestData.Import(TestData.HandChecked, out _);
        return new KpiCalculator(settings ?? TestData.MarchWeek()).Calculate(import, "hand-checked.csv", new DateTime(2026, 3, 7));
    }

    [Fact]
    public void Uses_the_requested_period()
    {
        var r = HandCheckedReport();
        Assert.Equal(new DateTime(2026, 3, 2), r.PeriodStart);
        Assert.Equal(new DateTime(2026, 3, 7), r.PeriodEnd);
        Assert.Equal("2 Mar 2026 to 6 Mar 2026", r.PeriodLabel);
    }

    [Fact]
    public void Counts_volumes_and_backlog()
    {
        var s = HandCheckedReport().Summary;
        Assert.Equal(5, s.Opened);         // INC1-INC5 opened in the week
        Assert.Equal(1, s.Cancelled);      // INC5
        Assert.Equal(4, s.Resolved);       // INC1, INC2, INC3 and INC6 (opened the week before)
        Assert.Equal(1, s.BacklogStart);   // INC6 was open on Monday morning
        Assert.Equal(1, s.BacklogEnd);     // INC4 is still open
    }

    [Fact]
    public void Calculates_resolution_sla_with_business_hours()
    {
        var s = HandCheckedReport().Summary;
        // INC1 2h vs 4h met; INC2 6h vs 4h breached; INC3 10 business hours vs 24 met; INC6 16 business hours vs 40 met.
        Assert.Equal(4, s.ResolutionSlaMeasured);
        Assert.Equal(1, s.ResolutionSlaBreached);
        Assert.Equal(75.0, s.ResolutionSlaPercent);
    }

    [Fact]
    public void Calculates_time_to_resolve_on_the_wall_clock()
    {
        var s = HandCheckedReport().Summary;
        // Wall-clock hours: 2, 6, 42 and 96. Median is halfway between 6 and 42.
        Assert.Equal(24.0, s.MttrMedianHours!.Value, 6);
        Assert.Equal(36.5, s.MttrMeanHours!.Value, 6);
    }

    [Fact]
    public void Calculates_reopen_and_first_time_fix_rates()
    {
        var s = HandCheckedReport().Summary;
        Assert.Equal(25.0, s.ReopenRatePercent);   // INC2
        Assert.Equal(50.0, s.FirstTimeFixPercent); // INC1 and INC3 never changed group
    }

    [Fact]
    public void Leaves_response_sla_empty_when_the_file_has_no_response_times() =>
        Assert.Null(HandCheckedReport().Summary.ResponseSlaPercent);

    [Fact]
    public void Breaks_down_by_priority_and_category()
    {
        var r = HandCheckedReport();
        var p1 = r.SlaByPriority.Single(p => p.Priority == Priority.P1);
        Assert.Equal(2, p1.Opened);
        Assert.Equal(50.0, p1.ResolutionSlaPercent);
        var categories = r.BreakdownFor(KpiCalculator.DimCategory)!;
        Assert.Equal(2, categories.Rows.Single(x => x.Name == "Network").Opened);
    }

    [Fact]
    public void Marks_tiles_against_the_target()
    {
        var tiles = HandCheckedReport().Tiles;
        var sla = tiles.Single(t => t.Name.Contains("Resolution SLA"));
        Assert.Equal(Rag.Red, sla.Rag);
        Assert.Equal("75.0%", sla.Value);
    }

    [Fact]
    public void A_looser_target_changes_the_result()
    {
        var settings = TestData.MarchWeek();
        settings.TargetFor(Priority.P1)!.ResolutionHours = 8;
        Assert.Equal(100.0, HandCheckedReport(settings).Summary.ResolutionSlaPercent);
    }

    [Fact]
    public void Can_use_the_sla_flag_from_the_file()
    {
        var import = TestData.Import(
            """
            Number,Opened,Priority,Resolved,Made SLA
            INC1,2026-03-02 10:00,P1,2026-03-02 20:00,true
            INC2,2026-03-02 10:00,P1,2026-03-02 11:00,false
            INC3,2026-03-02 10:00,P1,2026-03-02 11:00,false
            """, out _);
        var settings = TestData.MarchWeek();
        settings.SlaSource = SlaSource.FromFile;
        var r = new KpiCalculator(settings).Calculate(import, "x.csv");
        Assert.Equal(33.3, r.Summary.ResolutionSlaPercent);
    }

    [Fact]
    public void Chooses_daily_weekly_or_monthly_trend_from_the_period_length()
    {
        Assert.Equal("Daily", HandCheckedReport().TrendGranularity);
        var weeks = TestData.MarchWeek();
        weeks.To = new DateOnly(2026, 5, 31);
        Assert.Equal("Weekly", HandCheckedReport(weeks).TrendGranularity);
        var months = TestData.MarchWeek();
        months.To = new DateOnly(2026, 12, 31);
        Assert.Equal("Monthly", HandCheckedReport(months).TrendGranularity);
    }

    [Fact]
    public void Trend_totals_match_the_summary()
    {
        var r = HandCheckedReport();
        Assert.Equal(r.Summary.Opened, r.Trend.Sum(p => p.Opened));
        Assert.Equal(r.Summary.Resolved, r.Trend.Sum(p => p.Resolved));
        Assert.Equal(r.Summary.BacklogEnd, r.Trend[^1].BacklogAtEnd);
    }

    [Fact]
    public void Ages_the_open_backlog()
    {
        var r = HandCheckedReport();
        Assert.Equal(r.Summary.BacklogEnd, r.Aging.Sum(a => a.Count));
        Assert.Equal(1, r.Aging.Single(a => a.Label == "3 to 7 days").Count); // INC4: 4 days old
    }
}
