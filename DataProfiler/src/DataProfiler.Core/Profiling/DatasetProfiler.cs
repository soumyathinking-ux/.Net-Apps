using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using DataProfiler.Core.Import;
using DataProfiler.Core.Insights;

namespace DataProfiler.Core.Profiling;

/// <summary>Profiles a whole table: every column, plus duplicates, relationships and trends.</summary>
public static partial class DatasetProfiler
{
    private const int MaxCorrelationColumns = 25;
    private const int MaxTrendMeasures = 4;

    [GeneratedRegex(@"order|invoice|created|date|time|posted|transaction|booking|opened|logged|day|month|period", RegexOptions.IgnoreCase)]
    private static partial Regex PrimaryDateName();

    [GeneratedRegex(@"qty|quantity|count|units|amount|sales|revenue|cost|value|total|volume|hours|spend|profit|orders|tickets|visits|clicks|impressions|calls", RegexOptions.IgnoreCase)]
    private static partial Regex AdditiveName();

    [GeneratedRegex(@"price|rate|\bavg|average|mean|ratio|score|rating|lifetime|ltv|clv|\bunit|unit_|resolution|response|handling|turnaround|lead.?time|wait|\bage\b|margin|percent|pct|temp|humidity|pressure|duration|tenure|latitude|longitude|\blat\b|\blon|balance|stock|level|reading|speed|weight|height|size", RegexOptions.IgnoreCase)]
    private static partial Regex NonAdditiveName();

    /// <summary>True when adding the column up month by month makes sense (sales, hours), false for prices, rates and readings.</summary>
    internal static bool IsAdditive(ColumnProfile m) =>
        m.Role != ColumnRole.Percentage && m.Numeric is not null && !NonAdditiveName().IsMatch(m.Name) &&
        (m.Role == ColumnRole.Currency || (m.Numeric.Min >= 0 || m.Numeric.Negatives < m.Present * 0.05) && AdditiveName().IsMatch(m.Name));

    /// <summary>True for values so far from the rest (beyond 10 × IQR) that they are almost certainly typing errors.</summary>
    internal static bool IsExtreme(ColumnProfile m, double x)
    {
        if (m.Numeric is not { } n) return false;
        var iqr = n.Q3 - n.Q1;
        if (iqr <= 0) return false;
        // A long but genuine tail (big customers) stays in; only values dozens of times the typical one go.
        var typical = Math.Max(Math.Abs(n.Median), Math.Abs(n.Q3));
        return (x > n.Q3 + 10 * iqr || x < n.Q1 - 10 * iqr) && (typical == 0 || Math.Abs(x) > 50 * typical);
    }

    /// <summary>The money or volume column a manager would total first, e.g. Amount or Revenue.</summary>
    public static ColumnProfile? PrimaryMeasure(DatasetProfile p) =>
        p.Trends.Where(t => t.Measure is not null && t.Aggregation == "Sum").Select(t => p.Column(t.Measure!)).FirstOrDefault(c => c is not null)
        ?? p.Columns.Where(c => c.Role == ColumnRole.Currency && c.Numeric is not null && IsAdditive(c)).OrderByDescending(c => c.Present).FirstOrDefault()
        ?? p.Columns.Where(c => c.Role == ColumnRole.Currency && c.Numeric is not null).OrderByDescending(c => c.Present).FirstOrDefault();

    public static DatasetProfile Profile(LoadedTable table, DateTime? today = null, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var clock = Stopwatch.StartNew();
        var now = today ?? DateTime.Today;
        var rows = table.Rows;

        progress?.Report("Reading column types…");
        var columns = new ColumnProfile[table.ColumnCount];
        Parallel.For(0, table.ColumnCount, new ParallelOptions { CancellationToken = cancel },
            i => columns[i] = ColumnProfiler.Profile(table.Headers[i], i, rows, now));

        progress?.Report("Looking for duplicate rows…");
        var (dupCount, dupExamples) = FindDuplicateRows(rows, table.ColumnCount);

        var cells = (double)rows.Count * Math.Max(1, table.ColumnCount);
        var missingCells = columns.Sum(c => (double)c.Missing);
        var completeness = rows.Count == 0 ? 0 : 1 - missingCells / cells;

        progress?.Report("Measuring relationships…");
        var measures = columns.Where(c => c.IsMeasure && c.Kind == DataKind.Number && c.Present >= 10)
            .OrderBy(c => c.Index).Take(MaxCorrelationColumns).ToList();
        var correlations = Correlations(measures);
        var effects = CategoryEffects(columns, measures);

        progress?.Report("Building trends…");
        var trends = Trends(columns, measures, rows.Count);
        cancel.ThrowIfCancellationRequested();

        var keyCandidates = columns.Where(c => c.Missing == 0 && c.Present > 1 && c.Distinct == c.Present &&
                                               c.Role is ColumnRole.Identifier or ColumnRole.Code or ColumnRole.Email)
            .Select(c => c.Name).ToList();

        var profile = new DatasetProfile
        {
            Source = table.SourceName,
            Format = table.Format,
            Rows = rows.Count,
            TotalRows = table.TotalRowCount,
            Columns = columns,
            DuplicateRows = dupCount,
            DuplicateRowExamples = dupExamples,
            EmptyColumns = columns.Count(c => c.Role == ColumnRole.Empty),
            CompletenessShare = completeness,
            Quality = Score(columns, rows.Count, dupCount, completeness),
            KeyCandidates = keyCandidates,
            Correlations = correlations,
            CategoryEffects = effects,
            Trends = trends,
            Charts = SuggestCharts(columns, correlations, trends),
            Domain = GuessDomain(table.Headers),
            LoadNotes = table.LoadNotes,
            NumericMeasures = measures.Select(m => m.Name).ToList(),
            Headers = table.Headers,
            PreviewRows = rows.Take(1000).ToList(),
        };

        progress?.Report("Writing insights…");
        profile.Insights = InsightEngine.Generate(profile, now);
        profile.Quality = WithIssuePenalty(profile.Quality, profile.Insights);
        profile.ExecutiveSummary = InsightEngine.Summarise(profile);
        profile.Elapsed = clock.Elapsed;
        return profile;
    }

    private static (int Count, List<int> Examples) FindDuplicateRows(IReadOnlyList<object?[]> rows, int width)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        var examples = new List<int>();
        var sb = new StringBuilder();
        for (var r = 0; r < rows.Count; r++)
        {
            sb.Clear();
            var row = rows[r];
            for (var c = 0; c < width; c++)
            {
                if (c > 0) sb.Append('\u001F');
                if (c < row.Length) sb.Append(Values.ValueParser.Text(row[c]));
            }
            if (!seen.Add(sb.ToString()))
            {
                count++;
                if (examples.Count < 10) examples.Add(r);
            }
        }
        return (count, examples);
    }

    private static QualityScore Score(ColumnProfile[] columns, int rows, int dupRows, double completeness)
    {
        var typed = columns.Where(c => c.Kind is DataKind.Number or DataKind.Date or DataKind.Boolean).ToList();
        var typedPresent = typed.Sum(c => (double)c.Present);
        var validity = typedPresent == 0 ? 1 : 1 - typed.Sum(c => (double)c.Invalid) / typedPresent;

        var idCols = columns.Where(c => c.Role == ColumnRole.Identifier).ToList();
        var rowUnique = rows == 0 ? 1 : 1 - dupRows / (double)rows;
        var idUnique = idCols.Count == 0 ? 1 : idCols.Average(c => c.Present == 0 ? 1 : 1 - c.DuplicateIds / (double)c.Present);
        var uniqueness = (rowUnique + idUnique) / 2;

        var textCols = columns.Where(c => c.Text is not null).ToList();
        var textCells = textCols.Sum(c => (double)c.Present);
        var issues = textCols.Sum(c => (double)c.Text!.VariantRows + c.Text.LeadingTrailingSpaces * 0.25);
        var consistency = textCells == 0 ? 1 : 1 - Math.Min(1, issues / textCells);
        var ambiguousDates = columns.Count(c => c.Dates is { OrderAmbiguous: true });
        consistency = Math.Max(0, consistency - ambiguousDates * 0.05);

        var overall = 100 * (0.4 * completeness + 0.3 * validity + 0.15 * uniqueness + 0.15 * consistency);
        return new QualityScore(Math.Round(overall, 1), completeness, validity, uniqueness, consistency);
    }

    /// <summary>
    /// The cell-level score can't see problems such as repeated keys or impossible dates, so each
    /// critical issue and warning also takes points off (capped, so a big messy file isn't zeroed).
    /// </summary>
    internal static QualityScore WithIssuePenalty(QualityScore q, IReadOnlyList<Insight> insights)
    {
        var quality = insights.Where(i => i.Area is InsightArea.Quality or InsightArea.Structure or InsightArea.Distribution).ToList();
        var penalty = Math.Min(35, quality.Count(i => i.Severity == Severity.Critical) * 6 + quality.Count(i => i.Severity == Severity.Warning) * 2.5);
        return q with { Overall = Math.Round(Math.Max(0, q.Overall - penalty), 1), IssuePenalty = penalty };
    }

    internal static IReadOnlyList<Correlation> Correlations(IReadOnlyList<ColumnProfile> measures)
    {
        var result = new List<Correlation>();
        for (var i = 0; i < measures.Count; i++)
        for (var j = i + 1; j < measures.Count; j++)
        {
            var (r, nPairs) = Pearson(measures[i].Numbers, measures[j].Numbers);
            if (nPairs >= 10 && !double.IsNaN(r)) result.Add(new Correlation(measures[i].Name, measures[j].Name, r, nPairs));
        }
        return result.OrderByDescending(c => Math.Abs(c.R)).ToList();
    }

    internal static (double R, int N) Pearson(double?[] a, double?[] b)
    {
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
        var n = 0;
        var len = Math.Min(a.Length, b.Length);
        for (var i = 0; i < len; i++)
        {
            if (a[i] is not { } x || b[i] is not { } y) continue;
            n++;
            sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
        }
        if (n < 3) return (double.NaN, n);
        var cov = sxy - sx * sy / n;
        var vx = sxx - sx * sx / n;
        var vy = syy - sy * sy / n;
        if (vx <= 0 || vy <= 0) return (double.NaN, n);
        return (Math.Clamp(cov / Math.Sqrt(vx * vy), -1, 1), n);
    }

    private static IReadOnlyList<CategoryEffect> CategoryEffects(IReadOnlyList<ColumnProfile> columns, IReadOnlyList<ColumnProfile> measures)
    {
        var cats = columns.Where(c => c.Role is ColumnRole.Category or ColumnRole.Flag && c.Distinct is >= 2 and <= 30).ToList();
        var result = new List<CategoryEffect>();
        foreach (var cat in cats)
        foreach (var m in measures)
        {
            var groups = new Dictionary<string, (double Sum, double Sq, int N, string Label)>(StringComparer.Ordinal);
            double total = 0, totalSq = 0;
            var n = 0;
            for (var r = 0; r < m.Numbers.Length; r++)
            {
                if (m.Numbers[r] is not { } x || cat.Keys[r] is not { } key) continue;
                var g = groups.GetValueOrDefault(key, (0, 0, 0, cat.Display[r] ?? key));
                groups[key] = (g.Sum + x, g.Sq + x * x, g.N + 1, g.Label);
                total += x; totalSq += x * x; n++;
            }
            var valid = groups.Values.Where(g => g.N >= 3).ToList();
            if (valid.Count < 2 || n < 20) continue;
            var grand = total / n;
            var ssTotal = totalSq - n * grand * grand;
            if (ssTotal <= 0) continue;
            var ssBetween = valid.Sum(g => g.N * Math.Pow(g.Sum / g.N - grand, 2));
            var eta = ssBetween / ssTotal;
            if (eta < 0.06) continue;
            var hi = valid.OrderByDescending(g => g.Sum / g.N).First();
            var lo = valid.OrderBy(g => g.Sum / g.N).First();
            result.Add(new CategoryEffect(cat.Name, m.Name, Math.Min(1, eta), hi.Label, hi.Sum / hi.N, lo.Label, lo.Sum / lo.N, valid.Count));
        }
        return result.OrderByDescending(e => e.EtaSquared).Take(30).ToList();
    }

    /// <summary>The date column a business would plot against: well filled, months of history, a date-like name.</summary>
    internal static ColumnProfile? PrimaryDate(IReadOnlyList<ColumnProfile> columns) =>
        columns.Where(c => c.IsDate && c.Dates is { } d && d.ByMonth.Count >= 3 && c.MissingShare < 0.5)
            .OrderByDescending(c => (PrimaryDateName().IsMatch(c.Name) ? 0.3 : 0) + (1 - c.MissingShare) + Math.Min(c.Dates!.ByMonth.Count, 36) / 36.0)
            .FirstOrDefault();

    private static IReadOnlyList<TrendSeries> Trends(IReadOnlyList<ColumnProfile> columns, IReadOnlyList<ColumnProfile> measures, int rowCount)
    {
        var date = PrimaryDate(columns);
        if (date is null) return [];
        var cats = columns.Where(c => c.Role is ColumnRole.Category or ColumnRole.Flag && c.Distinct is >= 2 and <= 25).ToList();

        var result = new List<TrendSeries> { BuildTrend(date, null, cats, rowCount) };
        var picks = measures.OrderByDescending(m => IsAdditive(m) ? 1 : 0)
            .ThenByDescending(m => m.Role == ColumnRole.Currency ? 1 : 0)
            .ThenByDescending(m => AdditiveName().IsMatch(m.Name) ? 1 : 0)
            .ThenByDescending(m => m.Present).Take(MaxTrendMeasures);
        foreach (var m in picks) result.Add(BuildTrend(date, m, cats, rowCount));
        // Lead with the measure that has the most to say.
        return result.OrderByDescending(t => t.Measure is null ? 0 : 1)
            .ThenByDescending(t => t.Aggregation == "Sum" ? 1 : 0).ToList();
    }

    internal static TrendSeries BuildTrend(ColumnProfile date, ColumnProfile? measure, IReadOnlyList<ColumnProfile> cats, int rowCount)
    {
        var additive = measure is null || IsAdditive(measure);
        var aggregation = measure is null ? "Count" : additive ? "Sum" : "Average";
        var (from, to) = CoreMonths(date);
        var extremes = 0;

        var buckets = new SortedDictionary<DateTime, (double Sum, int N)>();
        for (var r = 0; r < rowCount; r++)
        {
            if (date.DateValues[r] is not { } d) continue;
            if (d < from || d >= to) continue;
            double v = 1;
            if (measure is not null)
            {
                if (measure.Numbers[r] is not { } x) continue;
                if (IsExtreme(measure, x)) { extremes++; continue; }
                v = x;
            }
            var m = new DateTime(d.Year, d.Month, 1);
            var b = buckets.GetValueOrDefault(m);
            buckets[m] = (b.Sum + v, b.N + 1);
        }

        // Fill empty months between first and last so the line shows gaps honestly.
        var points = new List<SeriesPoint>();
        if (buckets.Count > 0)
        {
            var first = buckets.Keys.First();
            var last = buckets.Keys.Last();
            var span = (last.Year - first.Year) * 12 + last.Month - first.Month;
            if (span <= 240)
            {
                for (var m = first; m <= last; m = m.AddMonths(1))
                {
                    var b = buckets.GetValueOrDefault(m);
                    points.Add(new SeriesPoint(m, b.N == 0 ? 0 : aggregation == "Average" ? b.Sum / b.N : b.Sum, b.N));
                }
            }
            else
            {
                points.AddRange(buckets.Select(kv => new SeriesPoint(kv.Key, aggregation == "Average" ? kv.Value.Sum / kv.Value.N : kv.Value.Sum, kv.Value.N)));
            }
        }

        var lastPartial = false;
        if (points.Count >= 2 && date.Dates is { } ds)
        {
            var lastMonth = points[^1].Month;
            var daysInMonth = DateTime.DaysInMonth(lastMonth.Year, lastMonth.Month);
            lastPartial = ds.CoreMax.Day < daysInMonth * 0.75;
        }

        var full = lastPartial ? points.Take(points.Count - 1).ToList() : points;
        var growth = Growth(full);

        TrendMove? drop = null, rise = null;
        if (full.Count >= 2)
        {
            double worst = -0.10, best = 0.10;
            int worstI = -1, bestI = -1;
            for (var i = 1; i < full.Count; i++)
            {
                var a = full[i - 1];
                var b = full[i];
                if (a.Rows < 5 || b.Rows < 5 || a.Value <= 0) continue;
                var change = (b.Value - a.Value) / Math.Abs(a.Value);
                if (change < worst) { worst = change; worstI = i; }
                if (change > best) { best = change; bestI = i; }
            }
            if (worstI > 0) drop = Move(full, worstI, date, measure, cats, rowCount, aggregation);
            if (bestI > 0) rise = Move(full, bestI, date, measure, cats, rowCount, aggregation);
        }

        return new TrendSeries
        {
            DateColumn = date.Name,
            Measure = measure?.Name,
            Aggregation = aggregation,
            Currency = measure?.Currency,
            IsPercent = measure?.Role == ColumnRole.Percentage,
            Points = points,
            LastMonthPartial = lastPartial,
            MonthlyGrowth = growth,
            BiggestDrop = drop,
            BiggestRise = rise,
            ExtremesLeftOut = extremes,
        };
    }

    /// <summary>The first and (exclusive) last month of the period the date column really covers.</summary>
    private static (DateTime From, DateTime To) CoreMonths(ColumnProfile date)
    {
        if (date.Dates is not { } ds) return (DateTime.MinValue, DateTime.MaxValue);
        return (new DateTime(ds.CoreMin.Year, ds.CoreMin.Month, 1), new DateTime(ds.CoreMax.Year, ds.CoreMax.Month, 1).AddMonths(1));
    }

    private static double Growth(IReadOnlyList<SeriesPoint> points)
    {
        if (points.Count < 3) return 0;
        var n = points.Count;
        var meanX = (n - 1) / 2.0;
        var meanY = points.Average(p => p.Value);
        if (meanY == 0) return 0;
        double num = 0, den = 0;
        for (var i = 0; i < n; i++)
        {
            num += (i - meanX) * (points[i].Value - meanY);
            den += (i - meanX) * (i - meanX);
        }
        return den == 0 ? 0 : num / den / Math.Abs(meanY);
    }

    /// <summary>Explains a month-on-month move by the category groups that changed most.</summary>
    private static TrendMove Move(IReadOnlyList<SeriesPoint> points, int i, ColumnProfile date, ColumnProfile? measure,
        IReadOnlyList<ColumnProfile> cats, int rowCount, string aggregation)
    {
        var before = points[i - 1];
        var after = points[i];
        var drivers = new List<DriverContribution>();
        if (aggregation != "Average" && cats.Count > 0)
        {
            var (from, to) = CoreMonths(date);
            var totalChange = after.Value - before.Value;
            List<DriverContribution>? bestList = null;
            var bestShare = 0.0;
            foreach (var cat in cats)
            {
                var prev = new Dictionary<string, (double V, string Label)>(StringComparer.Ordinal);
                var curr = new Dictionary<string, (double V, string Label)>(StringComparer.Ordinal);
                for (var r = 0; r < rowCount; r++)
                {
                    if (date.DateValues[r] is not { } d) continue;
                    if (d < from || d >= to) continue;
                    var m = new DateTime(d.Year, d.Month, 1);
                    Dictionary<string, (double V, string Label)> target;
                    if (m == before.Month) target = prev;
                    else if (m == after.Month) target = curr;
                    else continue;
                    double v = 1;
                    if (measure is not null)
                    {
                        if (measure.Numbers[r] is not { } x || IsExtreme(measure, x)) continue;
                        v = x;
                    }
                    var key = cat.Keys[r] ?? "(blank)";
                    var label = cat.Display[r] ?? "(blank)";
                    var cur = target.GetValueOrDefault(key, (0, label));
                    target[key] = (cur.V + v, cur.Label);
                }
                var list = prev.Keys.Union(curr.Keys).Select(k =>
                {
                    var a = prev.GetValueOrDefault(k).V;
                    var b = curr.GetValueOrDefault(k).V;
                    var label = curr.TryGetValue(k, out var c) ? c.Label : prev[k].Label;
                    var change = b - a;
                    return new DriverContribution(cat.Name, label.Trim(), a, b, change, totalChange == 0 ? 0 : change / totalChange);
                }).Where(d => Math.Sign(d.Change) == Math.Sign(totalChange))
                  .OrderByDescending(d => Math.Abs(d.Change)).Take(3).ToList();
                if (list.Count == 0) continue;
                var share = list[0].ShareOfChange;
                // Prefer the category where one group explains the most, but not a group that is nearly the whole total.
                if (share > bestShare && share < 1.5 && cat.Distinct >= 2)
                {
                    bestShare = share;
                    bestList = list;
                }
            }
            if (bestList is not null) drivers = bestList;
        }
        return new TrendMove { Month = after.Month, Before = before.Value, After = after.Value, Drivers = drivers };
    }

    private static IReadOnlyList<ChartSuggestion> SuggestCharts(IReadOnlyList<ColumnProfile> columns, IReadOnlyList<Correlation> correlations,
        IReadOnlyList<TrendSeries> trends)
    {
        var list = new List<ChartSuggestion>();
        var mainTrend = trends.FirstOrDefault(t => t.Measure is not null) ?? trends.FirstOrDefault();
        if (mainTrend is not null)
            list.Add(new ChartSuggestion(ChartKind.Line, $"{mainTrend.Label} by month", [mainTrend.DateColumn, mainTrend.Measure ?? "rows"],
                "A monthly line shows direction, seasonality and the months that need explaining."));
        foreach (var m in columns.Where(c => c.IsMeasure && c.Numeric is not null).Take(3))
            list.Add(new ChartSuggestion(ChartKind.Histogram, $"Spread of {m.Name}", [m.Name],
                m.Numeric!.Skewness > 1 ? "Values bunch at the low end with a long tail; a histogram shows where most of them sit." : "Shows where most values sit and any odd spikes."));
        foreach (var c in columns.Where(c => c.Role == ColumnRole.Category && c.Distinct is >= 2 and <= 15).Take(3))
            list.Add(new ChartSuggestion(c.Distinct <= 5 ? ChartKind.Donut : ChartKind.Bar, $"Rows by {c.Name}", [c.Name],
                c.Distinct <= 5 ? "Few groups: a donut shows the split at a glance." : "A sorted bar chart compares the groups."));
        if (correlations.Count(c => Math.Abs(c.R) >= 0.3) >= 2)
            list.Add(new ChartSuggestion(ChartKind.Heatmap, "Correlation heatmap", correlations.SelectMany(c => new[] { c.ColumnA, c.ColumnB }).Distinct().ToList(),
                "Shows at once which numbers move together."));
        var top = correlations.FirstOrDefault(c => Math.Abs(c.R) >= 0.5);
        if (top is not null)
            list.Add(new ChartSuggestion(ChartKind.Scatter, $"{top.ColumnA} against {top.ColumnB}", [top.ColumnA, top.ColumnB],
                $"They are {top.Strength}ly related (r = {top.R:0.00}); a scatter shows whether it holds across the range."));
        return list;
    }

    private static string GuessDomain(IReadOnlyList<string> headers)
    {
        var text = string.Join(" ", headers).ToLowerInvariant();
        (string Domain, string[] Words)[] domains =
        [
            ("sales", ["order", "sales", "revenue", "customer", "product", "invoice", "discount", "qty", "quantity", "price", "sku"]),
            ("finance", ["account", "ledger", "debit", "credit", "balance", "gl ", "cost centre", "cost center", "expense", "budget"]),
            ("HR", ["employee", "salary", "department", "hire", "joining", "designation", "manager", "attrition", "grade"]),
            ("IT service", ["incident", "ticket", "priority", "sla", "assignment", "resolved", "category", "requester"]),
            ("inventory", ["stock", "warehouse", "reorder", "supplier", "inventory", "on hand", "bin"]),
            ("marketing", ["campaign", "clicks", "impressions", "ctr", "channel", "leads", "conversion"]),
            ("customer", ["customer", "signup", "plan", "churn", "subscription", "lifetime", "ltv", "segment", "email", "tier"]),
            ("sensor", ["sensor", "device", "reading", "temperature", "humidity", "voltage", "timestamp"]),
        ];
        var best = domains.Select(d => (d.Domain, Score: d.Words.Count(w => text.Contains(w))))
            .OrderByDescending(x => x.Score).First();
        return best.Score >= 2 ? best.Domain : "general";
    }
}
