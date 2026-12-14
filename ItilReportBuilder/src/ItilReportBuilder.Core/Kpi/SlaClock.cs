namespace ItilReportBuilder.Core.Kpi;

/// <summary>Measures elapsed time either around the clock or in business hours only.</summary>
public sealed class SlaClock
{
    private readonly BusinessHours _hours;

    public SlaClock(BusinessHours hours) => _hours = hours;

    public TimeSpan Elapsed(DateTime from, DateTime to, bool twentyFourSeven)
    {
        if (to <= from) return TimeSpan.Zero;
        if (twentyFourSeven) return to - from;
        if (_hours.End <= _hours.Start || _hours.WorkingDays.Count == 0) return TimeSpan.Zero;

        var total = TimeSpan.Zero;
        for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
        {
            if (!IsWorkingDay(day)) continue;
            var windowStart = day + _hours.Start.ToTimeSpan();
            var windowEnd = day + _hours.End.ToTimeSpan();
            var start = from > windowStart ? from : windowStart;
            var end = to < windowEnd ? to : windowEnd;
            if (end > start) total += end - start;
        }
        return total;
    }

    public bool IsWorkingDay(DateTime day) =>
        _hours.WorkingDays.Contains(day.DayOfWeek) && !_hours.Holidays.Contains(DateOnly.FromDateTime(day));
}
