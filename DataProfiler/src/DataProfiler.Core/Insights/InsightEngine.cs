using DataProfiler.Core.Profiling;
using DataProfiler.Core.Values;
using static DataProfiler.Core.Values.NumberFormat;

namespace DataProfiler.Core.Insights;

/// <summary>
/// Turns a profile into findings a senior consultant would raise: what's wrong with the
/// data, what it means for any report built on it, and what to do next.
/// </summary>
public static class InsightEngine
{
    public static IReadOnlyList<Insight> Generate(DatasetProfile p, DateTime today)
    {
        var list = new List<Insight>();
        Structure(p, list);
        foreach (var c in p.Columns) ColumnFindings(p, c, list);
        Duplicates(p, list);
        Relationships(p, list);
        Trends(p, list);
        Concentration(p, list);
        Positives(p, list);

        return list
            .OrderBy(i => i.Severity switch { Severity.Critical => 0, Severity.Warning => 1, Severity.Opportunity => 2, Severity.Info => 3, _ => 4 })
            .ThenByDescending(i => i.Weight)
            .ToList();
    }

    private static string Cols(int n) => n == 1 ? "1 column" : $"{n} columns";
    private static string RowsText(long n) => n == 1 ? "1 row" : $"{Count(n)} rows";

    private static string V(ColumnProfile c, double value) =>
        c.Role == ColumnRole.Percentage ? Full(value, percent: true) : Full(value, c.Currency);

    private static string VS(ColumnProfile c, double value) =>
        c.Role == ColumnRole.Percentage ? Short(value, percent: true) : Short(value, c.Currency);

    private static string Quote(IEnumerable<string> values) => string.Join(", ", values.Select(v => $"\"{v}\""));

    private static void Structure(DatasetProfile p, List<Insight> list)
    {
        if (p.IsSampled)
            list.Add(new Insight(Severity.Info, InsightArea.Structure, $"Profiled a sample of {Count(p.Rows)} rows",
                $"The file has {Count(p.TotalRows)} rows. A sample of {Pct(p.Rows / (double)p.TotalRows)}, spread across the whole file, was analysed, which keeps shares and patterns accurate but scales down totals.",
                "Use the shares and patterns as they are; take exact totals from the source system.", [], 1));

        var empty = p.Columns.Where(c => c.Role == ColumnRole.Empty).ToList();
        if (empty.Count > 0)
            list.Add(new Insight(Severity.Warning, InsightArea.Structure, $"{Cols(empty.Count)} completely empty",
                $"{Quote(empty.Select(c => c.Name).Take(5))} {(empty.Count == 1 ? "has" : "have")} no values at all.",
                "Drop them from the extract, or check whether the export lost a field.", empty.Select(c => c.Name).ToList(), 3));

        var constant = p.Columns.Where(c => c.Role == ColumnRole.Constant).ToList();
        if (constant.Count > 0)
            list.Add(new Insight(Severity.Info, InsightArea.Structure, $"{Cols(constant.Count)} hold the same value on every row",
                string.Join("; ", constant.Take(4).Select(c => $"{c.Name} is always \"{c.TopValues.FirstOrDefault()?.Value}\"")) + ".",
                "They carry no information for analysis. Keep them only if a downstream system needs them.", constant.Select(c => c.Name).ToList(), 1));

        var generic = p.Columns.Where(c => c.Name.StartsWith("Column ", StringComparison.Ordinal) && int.TryParse(c.Name[7..], out _)).ToList();
        if (generic.Count > 0)
            list.Add(new Insight(Severity.Warning, InsightArea.Structure, $"{Cols(generic.Count)} have no header",
                $"Columns without a name were labelled {Quote(generic.Select(c => c.Name).Take(4))}.",
                "Name them in the source so nobody has to guess what they hold.", generic.Select(c => c.Name).ToList(), 2));

        if (p.KeyCandidates.Count == 0 && p.Rows > 20 && !p.Columns.Any(c => c.DuplicateIds > 0))
            list.Add(new Insight(Severity.Info, InsightArea.Structure, "No column uniquely identifies a row",
                "Every ID-like column either repeats or has blanks, so rows can't be matched back to the source one-to-one.",
                "Ask for a unique key (order number, ticket ID) in the extract before joining this data to anything else.", [], 2));
    }

    private static void ColumnFindings(DatasetProfile p, ColumnProfile c, List<Insight> list)
    {
        if (c.Role is ColumnRole.Empty) return;
        string[] cols = [c.Name];

        // Missing values.
        if (c.MissingShare >= 0.5)
            list.Add(new Insight(Severity.Critical, InsightArea.Quality, $"{c.Name} is mostly empty",
                $"{Pct(c.MissingShare)} of rows ({Count(c.Missing)} of {Count(c.Rows)}) have no {c.Name}.",
                $"Don't build a KPI on {c.Name} until the source fills it in; find out whether it's optional or a capture gap.", cols, 10 * c.MissingShare));
        else if (c.MissingShare >= 0.1)
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{Pct(c.MissingShare)} of {c.Name} is missing",
                $"{Count(c.Missing)} rows have no {c.Name}." + (c.IsMeasure ? " Totals and averages will quietly leave these rows out." : ""),
                c.IsMeasure ? "Report the number of blank rows next to any total, or fill the gaps from the source." : $"Decide whether a blank {c.Name} means \"unknown\" or \"not applicable\" and label it that way.", cols, 5 * c.MissingShare + 2));

        if (c.Placeholders > 0 && c.Placeholders >= c.Rows * 0.005)
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{c.Name} hides {Count(c.Placeholders)} blanks as text",
                $"Values such as {Quote(c.PlaceholderExamples.Take(3))} mean \"no value\" but look like data to Excel and Power BI.",
                "Replace them with true blanks at source so counts and filters behave.", cols, 3));

        // Type problems.
        if (c.Invalid > 0)
        {
            var share = c.Invalid / (double)Math.Max(1, c.Present);
            var kind = c.Kind switch { DataKind.Number => "numbers", DataKind.Date => "dates", DataKind.Boolean => "yes/no values", _ => "valid" };
            list.Add(new Insight(share >= 0.05 ? Severity.Critical : Severity.Warning, InsightArea.Quality,
                $"{Count(c.Invalid)} values in {c.Name} aren't {kind}",
                $"{c.Name} is {An(c.TypeLabel.ToLowerInvariant())} column, but {Pct(share)} of its values don't read as {kind}, e.g. {Quote(c.InvalidExamples.Take(3))}.",
                c.Kind == DataKind.Number ? "These rows drop out of every sum and average. Correct them at source or convert them in Power Query before reporting." : "Fix these entries so filters and date logic include them.",
                cols, 6 + share * 10));
        }
        else if (c.Kind == DataKind.Text && c.NumberLikeShare is >= 0.3 and < 0.8 && c.Role != ColumnRole.Identifier && c.Role != ColumnRole.Code)
        {
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{c.Name} mixes numbers and text",
                $"{Pct(c.NumberLikeShare)} of {c.Name} reads as numbers and the rest as text, so tools will treat the whole column as text.",
                "Split it into a number column and a notes column, or clean the text entries.", cols, 4));
        }

        if (c.Role == ColumnRole.Identifier && c.DuplicateIds > 0)
            list.Add(new Insight(Severity.Critical, InsightArea.Quality, $"{c.Name} repeats {Count(c.DuplicateIds)} times",
                $"{c.Name} looks like a unique key, but {Count(c.DuplicateIds)} values appear more than once, e.g. \"{c.TopValues.FirstOrDefault(t => t.Count > 1)?.Value}\" ({c.TopValues.FirstOrDefault(t => t.Count > 1)?.Count}×).",
                "Check whether these are true duplicates or line items. Counting distinct IDs and counting rows will give different answers.", cols, 9));

        if (c.Numeric is { } n && c.IsMeasure) NumericFindings(c, n, list);
        if (c.Dates is { } d) DateFindings(p, c, d, list);
        if (c.Text is { } t) TextFindings(c, t, list);
    }

    private static void NumericFindings(ColumnProfile c, NumericStats n, List<Insight> list)
    {
        string[] cols = [c.Name];
        if (n.ExtremeOutliers > 0)
        {
            var ex = n.OutlierExamples.Take(3).Select(x => V(c, x));
            var times = n.Median != 0 && n.OutlierExamples.Count > 0 ? Math.Abs(n.OutlierExamples[0] / n.Median) : 0;
            var timesText = times >= 5 ? $", the largest about {times:0}× the typical value of {V(c, n.Median)}" : $", against a typical value of {V(c, n.Median)}";
            var share = n.ExtremeOutliers / (double)c.Present;
            var sentinel = n.ExtremeOutliers >= 3 && n.OutlierExamples.Count >= 3 && n.OutlierExamples.Take(3).Distinct().Count() == 1;
            if (sentinel)
                list.Add(new Insight(Severity.Warning, InsightArea.Distribution, $"{c.Name} uses {V(c, n.OutlierExamples[0])} as a code",
                    $"{Count(n.ExtremeOutliers)} rows sit far outside the normal range, mostly at exactly {V(c, n.OutlierExamples[0])}{timesText}. A repeated value like that is usually an error or \"no reading\" code.",
                    "Find out what the code means and filter it out (or replace it with blank) before averaging.", cols, 6));
            else if (times < 50 && share >= 0.02)
                list.Add(new Insight(Severity.Info, InsightArea.Distribution, $"{c.Name} has a long tail of large values",
                    $"{Count(n.ExtremeOutliers)} values ({Pct(share)}) sit well above the rest, e.g. {string.Join(", ", ex)}{timesText}.",
                    "They look genuine rather than typos. Report the median and segment the big ones rather than removing them.", cols, 3));
            else
                list.Add(new Insight(Severity.Warning, InsightArea.Distribution,
                    $"{Count(n.ExtremeOutliers)} extreme values in {c.Name}",
                    $"Values such as {string.Join(", ", ex)} sit far outside the normal range{timesText}.",
                    times >= 50 ? "Check for typing errors such as extra zeros or a wrong unit before using totals." : "Confirm these are real. If they are, report the median alongside the average.",
                    cols, 5 + Math.Min(5, times / 20)));
        }

        if (n.Skewness > 2 && n.Mean > n.Median * 1.3 && n.Median > 0)
            list.Add(new Insight(Severity.Info, InsightArea.Distribution, $"A few large values pull up the average of {c.Name}",
                $"The average is {V(c, n.Mean)} but the median is {V(c, n.Median)}: most rows are small and a long tail of big ones lifts the mean.",
                $"Use the median when you describe a typical {c.Name}.", cols, 2));

        if (n.Negatives > 0 && n.Negatives < c.Present * 0.05 && n.Min < 0)
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{Count(n.Negatives)} negative values in {c.Name}",
                $"{c.Name} is almost always positive, but {Count(n.Negatives)} rows go as low as {V(c, n.Min)}.",
                "Check whether these are refunds, reversals or sign errors, and treat them consistently.", cols, 4));

        if (c.Role == ColumnRole.Percentage && (n.Max > 100 || n.Min < -100))
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{c.Name} has percentages outside 0–100",
                $"Values run from {Full(n.Min, percent: true)} to {Full(n.Max, percent: true)}.",
                "Check whether some rows were entered as fractions (0.25) and others as percentages (25).", cols, 4));

        if (n.Zeros > c.Present * 0.3 && c.Role is ColumnRole.Currency or ColumnRole.Measure)
            list.Add(new Insight(Severity.Info, InsightArea.Distribution, $"{Pct(n.Zeros / (double)c.Present)} of {c.Name} is exactly zero",
                $"{Count(n.Zeros)} rows have {c.Name} = 0.",
                "Confirm a zero is a real zero and not a stand-in for \"unknown\".", cols, 1.5));
    }

    private static void DateFindings(DatasetProfile p, ColumnProfile c, DateStats d, List<Insight> list)
    {
        string[] cols = [c.Name];
        if (d.OrderMixed)
            list.Add(new Insight(Severity.Critical, InsightArea.Quality, $"{c.Name} mixes day-first and month-first dates",
                $"Some values only make sense as DD/MM and others only as MM/DD, so dates like 03/04 are unreliable either way. Read as {(d.OrderUsed == DateOrder.DayFirst ? "day-first" : "month-first")} for now.",
                "Fix the export so every system writes the same format, ideally ISO (2026-04-03).", cols, 9));
        else if (d.OrderAmbiguous)
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{c.Name} could be read two ways",
                $"Every date has day and month of 12 or less, so 03/04 could be 3 April or 4 March. Read as day-first (Indian and UK style).",
                "If this file comes from a US system, switch the date setting to month-first.", cols, 5));

        if (d.FutureCount > 0 && !c.Name.Contains("due", StringComparison.OrdinalIgnoreCase) && !c.Name.Contains("expir", StringComparison.OrdinalIgnoreCase) && !c.Name.Contains("end", StringComparison.OrdinalIgnoreCase))
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{Count(d.FutureCount)} dates in {c.Name} are in the future",
                $"The latest is {d.Max:dd MMM yyyy}.",
                "Check for typing errors in the year, or for test records.", cols, 4));

        if (d.VeryOldCount > 0)
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{Count(d.VeryOldCount)} implausibly old dates in {c.Name}",
                $"The earliest is {d.Min:dd MMM yyyy}, often a placeholder such as 01/01/1900.",
                "Treat these as blanks.", cols, 4));

        if (d.EmptyMonths.Count > 0 && d.ByMonth.Count >= 4 && d.EmptyMonths.Count <= 12)
            list.Add(new Insight(Severity.Warning, InsightArea.Trend, $"No rows at all for {string.Join(", ", d.EmptyMonths.Take(3).Select(Month))}{(d.EmptyMonths.Count > 3 ? " and more" : "")}",
                $"{c.Name} runs from {Month(d.CoreMin)} to {Month(d.CoreMax)}, but {(d.EmptyMonths.Count == 1 ? "one month is" : $"{d.EmptyMonths.Count} months are")} missing completely.",
                "Check whether the extract skipped a period before you compare months.", cols, 6));
    }

    private static void TextFindings(ColumnProfile c, TextStats t, List<Insight> list)
    {
        string[] cols = [c.Name];
        if (t.Variants.Count > 0 && c.Role is ColumnRole.Category or ColumnRole.Code)
        {
            var g = t.Variants[0];
            list.Add(new Insight(Severity.Warning, InsightArea.Quality, $"{c.Name} spells the same value differently",
                $"{Quote(g.Spellings.Take(4))} are all \"{g.Canonical}\". {Count(t.VariantRows)} rows use a non-standard spelling across {t.Variants.Count} value{(t.Variants.Count == 1 ? "" : "s")}.",
                "Group-bys will split these into separate rows. Standardise the spelling at source, or trim and fix case in Power Query.", cols, 5 + Math.Min(3, t.VariantRows / 50.0)));
        }
        else if (t.LeadingTrailingSpaces > c.Present * 0.01)
        {
            list.Add(new Insight(Severity.Info, InsightArea.Quality, $"{Count(t.LeadingTrailingSpaces)} values in {c.Name} have stray spaces",
                "Leading or trailing spaces make identical values look different to lookups and joins.",
                "Trim the column before matching it to anything.", cols, 2));
        }
    }

    private static void Duplicates(DatasetProfile p, List<Insight> list)
    {
        if (p.DuplicateRows == 0) return;
        var share = p.DuplicateRows / (double)p.Rows;
        var money = DatasetProfiler.PrimaryMeasure(p);
        var impact = "";
        if (money is not null)
        {
            var dupSum = 0.0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var r = 0; r < p.Rows && r < money.Numbers.Length; r++)
            {
                var key = string.Join('\u001F', p.Columns.Select(col => col.Display.Length > r ? col.Display[r] : null));
                if (!seen.Add(key) && money.Numbers[r] is { } x) dupSum += x;
            }
            if (dupSum != 0) impact = $" They add {Short(dupSum, money.Currency)} to the total of {money.Name}, which would be overstated by that much.";
        }
        list.Add(new Insight(share >= 0.02 ? Severity.Critical : Severity.Warning, InsightArea.Quality,
            $"{RowsText(p.DuplicateRows)} are exact duplicates",
            $"{Pct(share)} of rows repeat another row in every column.{impact}",
            "Remove duplicates before you total anything, and find out whether the extract or the source system is doubling them.",
            [], 8 + share * 20));
    }

    private static void Relationships(DatasetProfile p, List<Insight> list)
    {
        foreach (var c in p.Correlations.Where(c => Math.Abs(c.R) >= 0.97).Take(3))
            list.Add(new Insight(Severity.Info, InsightArea.Relationship, $"{c.ColumnA} and {c.ColumnB} move almost in lockstep",
                $"Their correlation is {c.R:0.00}, so one is probably calculated from the other.",
                "Keep one of them in dashboards to avoid double counting the same signal.", [c.ColumnA, c.ColumnB], 3));

        foreach (var c in p.Correlations.Where(c => Math.Abs(c.R) is >= 0.5 and < 0.97).Take(3))
            list.Add(new Insight(Severity.Opportunity, InsightArea.Relationship,
                $"{c.ColumnA} and {c.ColumnB} {(c.R > 0 ? "rise together" : "move in opposite directions")}",
                $"A {c.Strength} {(c.R > 0 ? "positive" : "negative")} relationship (r = {c.R:0.00}) across {Count(c.Pairs)} rows.",
                c.R > 0 ? $"Worth exploring whether {c.ColumnA} drives {c.ColumnB}; correlation alone doesn't prove it." : $"Higher {c.ColumnA} goes with lower {c.ColumnB}: worth understanding why.",
                [c.ColumnA, c.ColumnB], 4 + Math.Abs(c.R)));

        foreach (var e in p.CategoryEffects.Where(e => e.EtaSquared >= 0.14).Take(3))
        {
            var m = p.Column(e.Measure)!;
            var ratio = e.LowestMean != 0 ? e.HighestMean / e.LowestMean : 0;
            list.Add(new Insight(Severity.Opportunity, InsightArea.Relationship,
                e.EtaSquared >= 0.9 ? $"{e.Measure} is effectively set by {e.Category}" : $"{e.Measure} depends strongly on {e.Category}",
                $"{e.Category} explains about {Pct(e.EtaSquared, 0)} of the variation in {e.Measure}. \"{e.HighestGroup}\" averages {V(m, e.HighestMean)}, against {V(m, e.LowestMean)} for \"{e.LowestGroup}\"{(ratio >= 2 ? $" ({ratio:0.#}× more)" : "")}.",
                e.EtaSquared >= 0.9
                    ? (p.Column(e.Category)?.Distinct ?? 0) >= 3
                        ? $"Treat {e.Measure} as a property of {e.Category} (like a price list) rather than a result to explain."
                        : $"Analyse {e.Measure} separately for \"{e.HighestGroup}\" and \"{e.LowestGroup}\"; mixing them makes any overall average meaningless."
                    : $"Always split {e.Measure} by {e.Category} in reporting; a single average hides the difference.",
                [e.Category, e.Measure], e.EtaSquared >= 0.9 ? 3 : 4 + e.EtaSquared * 3));
        }
    }

    private static void Trends(DatasetProfile p, List<Insight> list)
    {
        // Monthly moves are reported for the two most telling series only, so the list stays readable.
        var rank = 0;
        foreach (var t in p.Trends.Take(3))
        {
            var lead = rank++ < 2 && (t.Aggregation != "Average" || p.Trends.All(x => x.Aggregation == "Average"));
            var unitCol = t.Measure is null ? null : p.Column(t.Measure);
            string Fmt(double v) => t.IsPercent ? Short(v, percent: true) : t.Measure is null ? Count((long)Math.Round(v)) : Short(v, t.Currency);
            var subject = t.Measure is null ? "Row volume" : $"{t.Aggregation} of {t.Measure}".Replace("Sum of ", "Total ");

            if (lead && t.BiggestDrop is { } drop)
            {
                var driverText = "";
                var rec = $"Look at what changed in {drop.Month:MMMM yyyy}: pricing, supply, a lost account or a gap in the data.";
                if (drop.Drivers.Count > 0)
                {
                    var d0 = drop.Drivers[0];
                    driverText = $" {Pct(Math.Min(1, d0.ShareOfChange), 0)} of the fall came from {d0.Category} = \"{d0.Group}\" ({Fmt(d0.Before)} → {Fmt(d0.After)}).";
                    rec = $"Start with {d0.Category} \"{d0.Group}\": it explains most of the dip.";
                }
                list.Add(new Insight(Severity.Opportunity, InsightArea.Trend, $"{subject} fell {Pct(-drop.ChangeShare, 0)} in {drop.Month:MMM yyyy}",
                    $"It went from {Fmt(drop.Before)} in {drop.Month.AddMonths(-1):MMM} to {Fmt(drop.After)} in {drop.Month:MMM yyyy}.{driverText}{(t.ExtremesLeftOut > 0 ? $" ({Count(t.ExtremesLeftOut)} extreme values were left out so they can't fake a spike.)" : "")}",
                    rec, t.Measure is null ? [t.DateColumn] : [t.DateColumn, t.Measure], 6 + Math.Min(4, -drop.ChangeShare * 5)));
            }

            if (lead && t.BiggestRise is { } rise && rise.ChangeShare >= 0.2)
            {
                var driverText = rise.Drivers.Count > 0
                    ? $" Most of the increase came from {rise.Drivers[0].Category} = \"{rise.Drivers[0].Group}\" ({Fmt(rise.Drivers[0].Before)} → {Fmt(rise.Drivers[0].After)})."
                    : "";
                list.Add(new Insight(Severity.Opportunity, InsightArea.Trend, $"{subject} jumped {Pct(rise.ChangeShare, 0)} in {rise.Month:MMM yyyy}",
                    $"It went from {Fmt(rise.Before)} to {Fmt(rise.After)}.{driverText}",
                    "Find out what worked that month and whether it can be repeated.", t.Measure is null ? [t.DateColumn] : [t.DateColumn, t.Measure], 4 + Math.Min(3, rise.ChangeShare * 2)));
            }

            if (t == p.Trends[0] && Math.Abs(t.MonthlyGrowth) >= 0.02 && t.Points.Count >= 4)
                list.Add(new Insight(Severity.Info, InsightArea.Trend,
                    $"{subject} is {(t.MonthlyGrowth > 0 ? "growing" : "shrinking")} about {Pct(Math.Abs(t.MonthlyGrowth), 1)} a month",
                    $"A straight-line fit across {t.Points.Count - (t.LastMonthPartial ? 1 : 0)} full months points {(t.MonthlyGrowth > 0 ? "up" : "down")}.",
                    t.MonthlyGrowth > 0 ? "Plan capacity and targets for the trend, not the last month." : "Treat this as a sustained decline rather than a one-off and look for the cause.",
                    [t.DateColumn], 3 + Math.Min(3, Math.Abs(t.MonthlyGrowth) * 20)));

            if (t.LastMonthPartial && t == p.Trends[0])
                list.Add(new Insight(Severity.Info, InsightArea.Trend, $"{t.Points[^1].Month:MMMM yyyy} is only partly in the file",
                    $"The data stops part-way through the month, so its total will look low next to full months.",
                    "Leave the last month out of month-on-month comparisons, or label it as month-to-date.", [t.DateColumn], 2));
        }
    }

    private static void Concentration(DatasetProfile p, List<Insight> list)
    {
        var money = DatasetProfiler.PrimaryMeasure(p);
        if (money is null || !DatasetProfiler.IsAdditive(money)) return;
        foreach (var cat in p.Columns.Where(c => c.Role is ColumnRole.Category or ColumnRole.Code && c.Distinct is >= 5 and <= 5000).Take(6))
        {
            var sums = new Dictionary<string, (double Sum, string Label)>(StringComparer.Ordinal);
            double total = 0;
            for (var r = 0; r < money.Numbers.Length; r++)
            {
                if (money.Numbers[r] is not { } x || cat.Keys[r] is not { } k || DatasetProfiler.IsExtreme(money, x)) continue;
                var cur = sums.GetValueOrDefault(k, (0, cat.Display[r]!));
                sums[k] = (cur.Sum + x, cur.Label);
                total += x;
            }
            if (total <= 0 || sums.Count < 5) continue;
            var ordered = sums.Values.OrderByDescending(s => s.Sum).ToList();
            var topShare = ordered[0].Sum / total;
            var top20 = (int)Math.Max(1, Math.Ceiling(ordered.Count * 0.2));
            var top20Share = ordered.Take(top20).Sum(s => s.Sum) / total;
            if (topShare >= 0.35)
            {
                list.Add(new Insight(Severity.Opportunity, InsightArea.Distribution, $"One {cat.Name} brings in {Pct(topShare, 0)} of {money.Name}",
                    $"\"{ordered[0].Label}\" accounts for {Short(ordered[0].Sum, money.Currency)} of {Short(total, money.Currency)}.",
                    "It dominates the total, so any change there moves the whole number. Track it on its own line.", [cat.Name, money.Name], 5 + topShare * 3));
                return;
            }
            if (top20Share >= 0.7 && ordered.Count >= 10)
            {
                list.Add(new Insight(Severity.Opportunity, InsightArea.Distribution, $"The top {top20} of {ordered.Count} {cat.Name} values bring in {Pct(top20Share, 0)} of {money.Name}",
                    $"A classic 80/20 pattern, led by \"{ordered[0].Label}\" at {Short(ordered[0].Sum, money.Currency)}.",
                    $"Focus account management on the top {top20}; serve the long tail more cheaply.", [cat.Name, money.Name], 4 + top20Share));
                return;
            }
        }
    }

    private static void Positives(DatasetProfile p, List<Insight> list)
    {
        if (p.CompletenessShare >= 0.99 && p.Rows > 0)
            list.Add(new Insight(Severity.Good, InsightArea.Quality, "Almost every cell is filled in",
                $"{Pct(p.CompletenessShare)} of cells have a value.", "No action needed.", [], 1));
        if (p.DuplicateRows == 0 && p.Rows > 1)
            list.Add(new Insight(Severity.Good, InsightArea.Quality, "No duplicate rows", "Every row is distinct.", "No action needed.", [], 1));
        if (p.KeyCandidates.Count > 0)
            list.Add(new Insight(Severity.Good, InsightArea.Structure, $"{p.KeyCandidates[0]} is a clean unique key",
                $"It has a different value on every row and no blanks{(p.KeyCandidates.Count > 1 ? $" (also: {string.Join(", ", p.KeyCandidates.Skip(1).Take(3))})" : "")}.",
                "Use it to join this data to other sources.", [p.KeyCandidates[0]], 1));
        var typedClean = p.Columns.Where(c => c.Kind is DataKind.Number or DataKind.Date && c.Invalid == 0).ToList();
        var typed = p.Columns.Count(c => c.Kind is DataKind.Number or DataKind.Date);
        if (typed > 0 && typedClean.Count == typed)
            list.Add(new Insight(Severity.Good, InsightArea.Quality, "Every number and date column is clean",
                $"All {typed} numeric and date columns parse without errors.", "No action needed.", [], 1));
    }

    /// <summary>A short executive summary: what the file is, how trustworthy it is, and what matters most.</summary>
    public static string Summarise(DatasetProfile p)
    {
        var parts = new List<string>();
        var domain = p.Domain == "general" ? "" : $" of {p.Domain} data";
        var span = "";
        var date = DatasetProfiler.PrimaryDate(p.Columns);
        if (date?.Dates is { } d) span = $", covering {Month(d.CoreMin)} to {Month(d.CoreMax)}";
        parts.Add($"This file holds {Count(p.TotalRows)} rows and {p.ColumnCount} columns{domain}{span}.");

        var critical = p.InsightCount(Severity.Critical);
        var warnings = p.InsightCount(Severity.Warning);
        var quality = $"Data quality is {p.Quality.Grade.ToLowerInvariant()} at {p.Quality.Overall:0}/100";
        parts.Add(critical + warnings == 0
            ? $"{quality}, with no issues that would distort a report."
            : $"{quality}, with {(critical > 0 ? $"{critical} critical issue{(critical == 1 ? "" : "s")}" : "")}{(critical > 0 && warnings > 0 ? " and " : "")}{(warnings > 0 ? $"{warnings} warning{(warnings == 1 ? "" : "s")}" : "")} to resolve before the numbers are relied on.");

        var topIssue = p.Insights.FirstOrDefault(i => i.Severity is Severity.Critical or Severity.Warning);
        if (topIssue is not null) parts.Add($"The most important fix: {LowerFirst(topIssue.Title)}.");

        var signal = p.Insights.FirstOrDefault(i => i.Severity == Severity.Opportunity);
        if (signal is not null) parts.Add($"The headline business signal: {LowerFirst(signal.Title)}. {signal.Detail}");

        return string.Join(" ", parts);
    }

    private static string An(string word) =>
        (word.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(word[0])) ? "an " : "a ") + word;

    private static string LowerFirst(string s)
    {
        if (s.Length < 2) return s.ToLowerInvariant();
        // Keep column names and acronyms as written.
        return char.IsUpper(s[0]) && char.IsLower(s[1]) && !s.Contains(' ') ? char.ToLowerInvariant(s[0]) + s[1..] : s;
    }
}
