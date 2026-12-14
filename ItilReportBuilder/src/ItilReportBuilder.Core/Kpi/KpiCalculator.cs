using System.Globalization;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Kpi;

/// <summary>
/// Computes the ITIL incident KPIs for a reporting period. Definitions are in
/// docs/KPI-DEFINITIONS.md and repeated on every report.
/// </summary>
public sealed class KpiCalculator
{
    public const string DimPriority = "Priority";
    public const string DimCategory = "Category";
    public const string DimGroup = "Assignment group";
    public const string DimService = "Service";
    public const string DimChannel = "Channel";

    private readonly ReportSettings _settings;
    private readonly SlaClock _clock;

    public KpiCalculator(ReportSettings settings)
    {
        _settings = settings;
        _clock = new SlaClock(settings.BusinessHours);
    }

    public KpiReport Calculate(ImportResult import, string sourceName, DateTime? now = null)
    {
        var all = import.Tickets;
        var (start, end) = ResolvePeriod(all);

        var opened = all.Where(t => t.Opened >= start && t.Opened < end).ToList();
        var openedLive = opened.Where(t => !t.IsCancelled).ToList();
        var resolved = all.Where(t => !t.IsCancelled && t.EffectiveResolved is { } r && r >= start && r < end).ToList();

        var resolutionHours = resolved.Select(t => t.ResolutionTime!.Value.TotalHours).ToList();
        var responseHours = openedLive.Where(t => t.Responded is not null).Select(t => t.ResponseTime!.Value.TotalHours).ToList();
        var respondedMapped = all.Any(t => t.Responded is not null);

        var (resMet, resMeasured) = ResolutionSla(resolved);
        var (respMet, respMeasured) = respondedMapped ? ResponseSla(openedLive, end) : (0, 0);
        var openPastTarget = BacklogAt(all, end).Count(t => IsPastResolutionTarget(t, end));

        var reopenKnown = resolved.Where(t => t.ReopenCount is not null).ToList();
        var reassignKnown = resolved.Where(t => t.ReassignmentCount is not null).ToList();

        var summary = new KpiSummary
        {
            Opened = opened.Count,
            Resolved = resolved.Count,
            Cancelled = opened.Count(t => t.IsCancelled),
            BacklogStart = BacklogAt(all, start).Count(),
            BacklogEnd = BacklogAt(all, end).Count(),
            MttrMeanHours = Mean(resolutionHours),
            MttrMedianHours = Percentile(resolutionHours, 0.5),
            MttrP90Hours = Percentile(resolutionHours, 0.9),
            ResponseMeanHours = Mean(responseHours),
            ResponseMedianHours = Percentile(responseHours, 0.5),
            ResolutionSlaPercent = Pct(resMet, resMeasured),
            ResolutionSlaMeasured = resMeasured,
            ResolutionSlaBreached = resMeasured - resMet,
            ResponseSlaPercent = respondedMapped ? Pct(respMet, respMeasured) : null,
            ResponseSlaMeasured = respMeasured,
            ReopenRatePercent = reopenKnown.Count == 0 ? null : Pct(reopenKnown.Count(t => t.ReopenCount > 0), reopenKnown.Count),
            FirstTimeFixPercent = reassignKnown.Count == 0 ? null : Pct(reassignKnown.Count(t => t.ReassignmentCount == 0), reassignKnown.Count),
            OpenPastResolutionTarget = openPastTarget,
        };

        var breakdowns = new List<Breakdown> { Breakdown(DimPriority, all, start, end, t => t.Priority.Label()) };
        AddIfUsed(breakdowns, DimCategory, all, start, end, t => t.Category);
        AddIfUsed(breakdowns, DimGroup, all, start, end, t => t.AssignmentGroup);
        AddIfUsed(breakdowns, DimService, all, start, end, t => t.Service);
        AddIfUsed(breakdowns, DimChannel, all, start, end, t => t.Channel);

        var (trend, granularity) = Trend(all, start, end);
        var slaByPriority = SlaByPriority(all, start, end, respondedMapped);
        var aging = Aging(all, end);

        return new KpiReport
        {
            Title = string.IsNullOrWhiteSpace(_settings.Title) ? "Incident Management KPI Report" : _settings.Title.Trim(),
            Organisation = _settings.Organisation.Trim(),
            SourceName = sourceName,
            PeriodStart = start,
            PeriodEnd = end,
            GeneratedAt = now ?? DateTime.Now,
            Summary = summary,
            Tiles = Tiles(summary),
            SlaByPriority = slaByPriority,
            Breakdowns = breakdowns,
            Trend = trend,
            TrendGranularity = granularity,
            Aging = aging,
            Highlights = Highlights(summary, breakdowns, slaByPriority, import.Quality, start, end),
            Quality = import.Quality,
            Settings = _settings.Clone(),
            TicketsInFile = all.Count,
        };
    }

    public (DateTime start, DateTime end) ResolvePeriod(IReadOnlyList<Ticket> tickets)
    {
        if (tickets.Count == 0)
        {
            var today = DateTime.Today;
            return (today, today.AddDays(1));
        }

        var minDate = tickets.Min(t => t.Opened).Date;
        var maxDate = tickets
            .SelectMany(t => new[] { t.Opened, t.Responded ?? t.Opened, t.Resolved ?? t.Opened, t.Closed ?? t.Opened })
            .Max().Date;

        var start = _settings.From?.ToDateTime(TimeOnly.MinValue) ?? minDate;
        var lastDay = _settings.To?.ToDateTime(TimeOnly.MinValue) ?? maxDate;
        if (lastDay < start) (start, lastDay) = (lastDay, start);
        return (start, lastDay.AddDays(1));
    }

    // ---------- Backlog ----------

    /// <summary>Tickets open at an instant: opened before it, not cancelled, not resolved by then.</summary>
    internal static IEnumerable<Ticket> BacklogAt(IEnumerable<Ticket> tickets, DateTime at) =>
        tickets.Where(t => t.Opened < at && !t.IsCancelled && (t.EffectiveResolved is not { } r || r >= at));

    // ---------- SLA ----------

    private (int met, int measured) ResolutionSla(IEnumerable<Ticket> resolved)
    {
        int met = 0, measured = 0;
        foreach (var t in resolved)
        {
            var outcome = ResolutionMet(t);
            if (outcome is null) continue;
            measured++;
            if (outcome.Value) met++;
        }
        return (met, measured);
    }

    /// <summary>Met, breached, or null when it can't be judged (unknown priority, no target).</summary>
    public bool? ResolutionMet(Ticket t)
    {
        if (_settings.SlaSource == SlaSource.FromFile && t.SlaMetFromFile is { } flag) return flag;
        if (t.EffectiveResolved is not { } done) return null;
        var target = _settings.TargetFor(t.Priority);
        if (target is null || target.ResolutionHours <= 0) return null;
        return _clock.Elapsed(t.Opened, done, target.TwentyFourSeven).TotalHours <= target.ResolutionHours + 1e-9;
    }

    private (int met, int measured) ResponseSla(IEnumerable<Ticket> openedLive, DateTime asOf)
    {
        int met = 0, measured = 0;
        foreach (var t in openedLive)
        {
            var outcome = ResponseMet(t, asOf);
            if (outcome is null) continue;
            measured++;
            if (outcome.Value) met++;
        }
        return (met, measured);
    }

    /// <summary>
    /// A resolution counts as a response if no response was recorded. A ticket with
    /// neither, still inside its target at the end of the period, is pending (null).
    /// </summary>
    public bool? ResponseMet(Ticket t, DateTime asOf)
    {
        var target = _settings.TargetFor(t.Priority);
        if (target is null || target.ResponseHours <= 0) return null;
        var respondedAt = Min(t.Responded, t.EffectiveResolved);
        if (respondedAt is { } r)
            return _clock.Elapsed(t.Opened, r, target.TwentyFourSeven).TotalHours <= target.ResponseHours + 1e-9;
        var elapsed = _clock.Elapsed(t.Opened, asOf, target.TwentyFourSeven).TotalHours;
        return elapsed > target.ResponseHours ? false : null;
    }

    public bool IsPastResolutionTarget(Ticket t, DateTime asOf)
    {
        var target = _settings.TargetFor(t.Priority);
        if (target is null || target.ResolutionHours <= 0) return false;
        return _clock.Elapsed(t.Opened, asOf, target.TwentyFourSeven).TotalHours > target.ResolutionHours;
    }

    private List<PrioritySla> SlaByPriority(IReadOnlyList<Ticket> all, DateTime start, DateTime end, bool respondedMapped)
    {
        var result = new List<PrioritySla>();
        var priorities = all.Select(t => t.Priority).Distinct().OrderBy(p => p == Priority.Unknown ? 99 : (int)p);
        foreach (var p in priorities)
        {
            var opened = all.Where(t => t.Priority == p && t.Opened >= start && t.Opened < end && !t.IsCancelled).ToList();
            var resolved = all.Where(t => t.Priority == p && !t.IsCancelled && t.EffectiveResolved is { } r && r >= start && r < end).ToList();
            if (opened.Count == 0 && resolved.Count == 0) continue;
            var target = _settings.TargetFor(p);
            var (resMet, resMeasured) = ResolutionSla(resolved);
            var (respMet, respMeasured) = respondedMapped ? ResponseSla(opened, end) : (0, 0);
            result.Add(new PrioritySla(
                p,
                target is null ? "none" : Format.TargetHours(target.ResponseHours, target.TwentyFourSeven),
                target is null ? "none" : Format.TargetHours(target.ResolutionHours, target.TwentyFourSeven),
                opened.Count,
                resolved.Count,
                respondedMapped ? Pct(respMet, respMeasured) : null,
                Pct(resMet, resMeasured),
                Percentile(resolved.Select(t => t.ResolutionTime!.Value.TotalHours).ToList(), 0.5),
                BacklogAt(all.Where(t => t.Priority == p), end).Count(t => IsPastResolutionTarget(t, end))));
        }
        return result;
    }

    // ---------- Breakdowns ----------

    private void AddIfUsed(List<Breakdown> list, string dimension, IReadOnlyList<Ticket> all, DateTime start, DateTime end, Func<Ticket, string> key)
    {
        if (all.All(t => key(t) == "(blank)")) return;
        list.Add(Breakdown(dimension, all, start, end, key));
    }

    private Breakdown Breakdown(string dimension, IReadOnlyList<Ticket> all, DateTime start, DateTime end, Func<Ticket, string> key)
    {
        var openedTotal = all.Count(t => t.Opened >= start && t.Opened < end);
        var respondedMapped = all.Any(t => t.Responded is not null);
        var rows = all
            .GroupBy(key)
            .Select(g =>
            {
                var opened = g.Where(t => t.Opened >= start && t.Opened < end).ToList();
                var resolved = g.Where(t => !t.IsCancelled && t.EffectiveResolved is { } r && r >= start && r < end).ToList();
                var (resMet, resMeasured) = ResolutionSla(resolved);
                var (respMet, respMeasured) = respondedMapped ? ResponseSla(opened.Where(t => !t.IsCancelled), end) : (0, 0);
                return new BreakdownRow(
                    g.Key,
                    opened.Count,
                    resolved.Count,
                    BacklogAt(g, end).Count(),
                    openedTotal == 0 ? 0 : Math.Round(100.0 * opened.Count / openedTotal, 1),
                    Percentile(resolved.Select(t => t.ResolutionTime!.Value.TotalHours).ToList(), 0.5),
                    Pct(resMet, resMeasured),
                    respondedMapped ? Pct(respMet, respMeasured) : null);
            })
            .Where(r => r.Opened > 0 || r.Resolved > 0 || r.Backlog > 0)
            .OrderByDescending(r => dimension == DimPriority ? 0 : r.Opened)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new Breakdown(dimension, rows);
    }

    // ---------- Trend ----------

    private (List<TrendPoint>, string) Trend(IReadOnlyList<Ticket> all, DateTime start, DateTime end)
    {
        var days = (end - start).TotalDays;
        var granularity = _settings.Granularity switch
        {
            TrendGranularity.Auto => days <= 31 ? TrendGranularity.Day : days <= 182 ? TrendGranularity.Week : TrendGranularity.Month,
            var g => g,
        };

        var buckets = new List<(DateTime s, DateTime e, string label)>();
        var inv = CultureInfo.InvariantCulture;
        switch (granularity)
        {
            case TrendGranularity.Day:
                for (var d = start; d < end; d = d.AddDays(1))
                    buckets.Add((d, d.AddDays(1), d.ToString("dd MMM", inv)));
                break;
            case TrendGranularity.Week:
                var monday = start.AddDays(-(((int)start.DayOfWeek + 6) % 7));
                for (var w = monday; w < end; w = w.AddDays(7))
                    buckets.Add((w < start ? start : w, w.AddDays(7) > end ? end : w.AddDays(7), "w/c " + w.ToString("dd MMM", inv)));
                break;
            default:
                var first = new DateTime(start.Year, start.Month, 1);
                for (var m = first; m < end; m = m.AddMonths(1))
                    buckets.Add((m < start ? start : m, m.AddMonths(1) > end ? end : m.AddMonths(1), m.ToString("MMM yyyy", inv)));
                break;
        }

        var points = buckets.Select(b =>
        {
            var resolved = all.Where(t => !t.IsCancelled && t.EffectiveResolved is { } r && r >= b.s && r < b.e).ToList();
            var (met, measured) = ResolutionSla(resolved);
            return new TrendPoint(
                b.label, b.s, b.e,
                all.Count(t => t.Opened >= b.s && t.Opened < b.e),
                resolved.Count,
                BacklogAt(all, b.e).Count(),
                Pct(met, measured),
                Percentile(resolved.Select(t => t.ResolutionTime!.Value.TotalHours).ToList(), 0.5));
        }).ToList();

        var label = granularity switch { TrendGranularity.Day => "Daily", TrendGranularity.Week => "Weekly", _ => "Monthly" };
        return (points, label);
    }

    // ---------- Aging ----------

    internal static readonly (string label, double minDays, double maxDays)[] AgingBands =
    [
        ("Under 1 day", 0, 1),
        ("1 to 3 days", 1, 3),
        ("3 to 7 days", 3, 7),
        ("7 to 30 days", 7, 30),
        ("Over 30 days", 30, double.MaxValue),
    ];

    private static List<AgingBucket> Aging(IReadOnlyList<Ticket> all, DateTime asOf)
    {
        var backlog = BacklogAt(all, asOf).ToList();
        return AgingBands.Select(b =>
        {
            var inBand = backlog.Where(t => (asOf - t.Opened).TotalDays >= b.minDays && (asOf - t.Opened).TotalDays < b.maxDays).ToList();
            var byPriority = inBand.GroupBy(t => t.Priority).ToDictionary(g => g.Key, g => g.Count());
            return new AgingBucket(b.label, inBand.Count, byPriority);
        }).ToList();
    }

    // ---------- Tiles & highlights ----------

    private List<KpiTile> Tiles(KpiSummary s)
    {
        var target = _settings.SlaTargetPercent;
        Rag SlaRag(double? pct) => pct is not { } p ? Rag.None : p >= target ? Rag.Green : p >= target - 5 ? Rag.Amber : Rag.Red;

        var backlogChange = s.BacklogEnd - s.BacklogStart;
        var backlogRag = s.BacklogStart == 0
            ? (s.BacklogEnd == 0 ? Rag.Green : Rag.None)
            : backlogChange <= 0 ? Rag.Green : backlogChange <= s.BacklogStart * 0.1 ? Rag.Amber : Rag.Red;

        var tiles = new List<KpiTile>
        {
            new("opened", "Incidents opened", Format.Number(s.Opened), s.Cancelled > 0 ? $"{Format.Number(s.Cancelled)} cancelled" : "in the period", Rag.None,
                "Incidents logged during the period, cancelled ones included."),
            new("resolved", "Incidents resolved", Format.Number(s.Resolved), s.Opened > 0 ? $"{Format.Percent(100.0 * s.Resolved / s.Opened)} of opened" : "", Rag.None,
                "Incidents whose resolved time (or closed time, if no resolved time) falls in the period. Cancelled ones excluded."),
            new("backlog", "Open backlog", Format.Number(s.BacklogEnd), $"{(backlogChange >= 0 ? "+" : "")}{Format.Number(backlogChange)} vs period start", backlogRag,
                "Incidents open at the end of the period: opened before it ends, not cancelled, not yet resolved. Green if it shrank, amber if it grew by up to 10%."),
            new("mttr", "Median time to resolve", Format.Hours(s.MttrMedianHours), $"Mean {Format.Hours(s.MttrMeanHours)}, P90 {Format.Hours(s.MttrP90Hours)}", Rag.None,
                "Elapsed (calendar) time from opened to resolved, for incidents resolved in the period. Median is the headline because a few very old tickets skew the mean."),
            new("res-sla", "Resolution SLA met", Format.Percent(s.ResolutionSlaPercent), $"{Format.Number(s.ResolutionSlaBreached)} breached, target {Format.Percent(target)}", SlaRag(s.ResolutionSlaPercent),
                "Share of incidents resolved in the period that were resolved within their priority's target, measured on the SLA clock (24x7 or business hours)."),
            new("resp-sla", "Response SLA met", Format.Percent(s.ResponseSlaPercent), s.ResponseSlaPercent is null ? "no first-response column" : $"median response {Format.Hours(s.ResponseMedianHours)}", SlaRag(s.ResponseSlaPercent),
                "Share of incidents opened in the period that got a first response (or a resolution) within target. Tickets still inside their target are left out until they respond or breach."),
            new("reopen", "Reopen rate", Format.Percent(s.ReopenRatePercent), s.ReopenRatePercent is null ? "no reopen column" : "of resolved incidents",
                s.ReopenRatePercent is not { } r ? Rag.None : r <= 5 ? Rag.Green : r <= 10 ? Rag.Amber : Rag.Red,
                "Share of incidents resolved in the period that were reopened at least once. Green up to 5%, amber up to 10%."),
            new("ftf", "Fixed without reassignment", Format.Percent(s.FirstTimeFixPercent), s.FirstTimeFixPercent is null ? "no reassignment column" : "no hand-offs between groups",
                s.FirstTimeFixPercent is not { } f ? Rag.None : f >= 70 ? Rag.Green : f >= 50 ? Rag.Amber : Rag.Red,
                "Share of incidents resolved in the period with a reassignment count of 0. Green from 70%, amber from 50%."),
        };
        return tiles;
    }

    private List<string> Highlights(KpiSummary s, List<Breakdown> breakdowns, List<PrioritySla> sla, DataQualityReport quality, DateTime start, DateTime end)
    {
        var list = new List<string>();
        var target = _settings.SlaTargetPercent;

        list.Add($"{Format.Number(s.Opened)} incidents were opened and {Format.Number(s.Resolved)} resolved between {Format.Date(start)} and {Format.Date(end.AddDays(-1))}.");

        if (s.ResolutionSlaPercent is { } res)
        {
            var verdict = res >= target ? "meeting" : "below";
            var line = $"Resolution SLA was {Format.Percent(res)}, {verdict} the {Format.Percent(target)} target.";
            var worst = sla.Where(p => p.ResolutionSlaPercent is not null && p.Resolved >= 5).OrderBy(p => p.ResolutionSlaPercent).FirstOrDefault();
            if (worst is not null && worst.ResolutionSlaPercent < target)
                line += $" {worst.Priority.Short()} was weakest at {Format.Percent(worst.ResolutionSlaPercent)}.";
            list.Add(line);
        }

        var change = s.BacklogEnd - s.BacklogStart;
        list.Add(change switch
        {
            > 0 => $"The open backlog grew by {Format.Number(change)}, from {Format.Number(s.BacklogStart)} to {Format.Number(s.BacklogEnd)}: more came in than was resolved.",
            < 0 => $"The open backlog fell by {Format.Number(-change)}, from {Format.Number(s.BacklogStart)} to {Format.Number(s.BacklogEnd)}.",
            _ => $"The open backlog held steady at {Format.Number(s.BacklogEnd)}.",
        });

        if (s.OpenPastResolutionTarget > 0)
            list.Add($"{Format.Number(s.OpenPastResolutionTarget)} open incidents are already past their resolution target.");

        var category = breakdowns.FirstOrDefault(b => b.Dimension == DimCategory)?.Rows.FirstOrDefault(r => r.Name != "(blank)");
        if (category is not null && category.Opened > 0)
            list.Add($"{category.Name} was the largest category, {Format.Percent(category.SharePercent)} of incidents opened.");

        var slowGroup = breakdowns.FirstOrDefault(b => b.Dimension == DimGroup)?.Rows
            .Where(r => r.Resolved >= 10 && r.MttrMedianHours is not null)
            .OrderByDescending(r => r.MttrMedianHours)
            .FirstOrDefault();
        if (slowGroup is not null)
            list.Add($"{slowGroup.Name} had the longest median resolution time among busy groups: {Format.Hours(slowGroup.MttrMedianHours)}.");

        if (s.ReopenRatePercent is > 5)
            list.Add($"{Format.Percent(s.ReopenRatePercent)} of resolved incidents were reopened, above the usual 5% comfort level.");

        if (quality.SkippedRows > 0)
            list.Add($"{Format.Number(quality.SkippedRows)} rows of the file could not be used; see Data quality.");

        return list;
    }

    // ---------- Maths ----------

    internal static double? Mean(IReadOnlyCollection<double> values) => values.Count == 0 ? null : values.Average();

    /// <summary>Linear-interpolated percentile (same method as Excel's PERCENTILE.INC).</summary>
    internal static double? Percentile(IReadOnlyCollection<double> values, double p)
    {
        if (values.Count == 0) return null;
        var sorted = values.OrderBy(v => v).ToArray();
        var rank = p * (sorted.Length - 1);
        var lo = (int)Math.Floor(rank);
        var hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    internal static double? Pct(int part, int whole) => whole == 0 ? null : Math.Round(100.0 * part / whole, 1);

    private static DateTime? Min(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : a < b ? a : b;
}
