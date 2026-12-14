using System.Globalization;
using System.Text.RegularExpressions;
using DataProfiler.Core.Values;

namespace DataProfiler.Core.Profiling;

/// <summary>Works out a column's type and meaning, and measures everything about its values.</summary>
public static partial class ColumnProfiler
{
    private const double TypeThreshold = 0.8;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^(https?://|www\.)\S+$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"^\+?[\d\s\-().]{7,20}$")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"(^|[\s_\-.])(id|no|num|number|code|key|ref|reference|sku|uuid|guid)$|^id[\s_\-]|_id$|Id$", RegexOptions.IgnoreCase)]
    private static partial Regex IdNameRegex();

    [GeneratedRegex(@"amount|price|revenue|sales|cost|salary|value|total|profit|fee|spend|budget|income|payment|paid|balance|mrp|gmv|ctc", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyNameRegex();

    [GeneratedRegex(@"\bctc\b|\binr\b|rupee|lakh|crore|\(rs\.?\)|\brs\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex RupeeNameRegex();

    [GeneratedRegex(@"%|percent|pct|rate|ratio|share|margin", RegexOptions.IgnoreCase)]
    private static partial Regex PercentNameRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static ColumnProfile Profile(string name, int index, IReadOnlyList<object?[]> rows, DateTime today)
    {
        var n = rows.Count;
        var raw = new object?[n];
        for (var r = 0; r < n; r++) raw[r] = index < rows[r].Length ? rows[r][index] : null;

        var missing = 0;
        var placeholders = 0;
        var placeholderExamples = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var present = new List<int>(n);
        for (var r = 0; r < n; r++)
        {
            var v = raw[r];
            if (ValueParser.IsBlank(v)) { missing++; continue; }
            if (ValueParser.IsPlaceholder(v))
            {
                missing++;
                placeholders++;
                if (placeholderExamples.Count < 5) placeholderExamples.Add(v!.ToString()!.Trim());
                continue;
            }
            present.Add(r);
        }

        if (present.Count == 0)
        {
            return new ColumnProfile
            {
                Name = name, Index = index, Kind = DataKind.Empty, Role = ColumnRole.Empty, Rows = n,
                Missing = missing, Placeholders = placeholders, PlaceholderExamples = placeholderExamples.ToList(),
                Keys = new string?[n], Display = new string?[n], Numbers = new double?[n], DateValues = new DateTime?[n],
            };
        }

        // Type votes.
        var boolHits = 0;
        var numberHits = 0;
        var percentHints = 0;
        var currencyVotes = new Dictionary<string, int>();
        var nativeDates = 0;
        foreach (var r in present)
        {
            var v = raw[r];
            if (v is DateTime) nativeDates++;
            if (v is bool || (v is string && ValueParser.TryParseBool(v, out _))) boolHits++;
            if (ValueParser.TryParseNumber(v, out _, out var hints, out var cur))
            {
                numberHits++;
                if (hints.HasFlag(NumberHints.Percent)) percentHints++;
                if (cur is not null) currencyVotes[cur] = currencyVotes.GetValueOrDefault(cur) + 1;
            }
        }

        var order = DateValueParser.DetectOrder(present.Select(r => raw[r]));
        var dateHits = 0;
        foreach (var r in present)
            if (DateValueParser.TryParse(raw[r], order.Order, out _)) dateHits++;

        double p = present.Count;
        DataKind kind;
        if (nativeDates / p >= TypeThreshold || (dateHits / p >= TypeThreshold && dateHits > numberHits)) kind = DataKind.Date;
        else if (boolHits / p >= 0.95) kind = DataKind.Boolean;
        else if (numberHits / p >= TypeThreshold) kind = DataKind.Number;
        else if (dateHits / p >= TypeThreshold) kind = DataKind.Date;
        else kind = DataKind.Text;

        var numbers = new double?[n];
        var dates = new DateTime?[n];
        var keys = new string?[n];
        var display = new string?[n];
        var invalid = 0;
        var invalidExamples = new List<string>();

        foreach (var r in present)
        {
            var v = raw[r];
            var text = ValueParser.Text(v);
            display[r] = text;
            var ok = true;
            switch (kind)
            {
                case DataKind.Number:
                    if (ValueParser.TryParseNumber(v, out var d)) { numbers[r] = d; keys[r] = d.ToString("R", CultureInfo.InvariantCulture); }
                    else ok = false;
                    break;
                case DataKind.Date:
                    if (DateValueParser.TryParse(v, order.Order, out var dt)) { dates[r] = dt; keys[r] = dt.ToString("O", CultureInfo.InvariantCulture); }
                    else ok = false;
                    break;
                case DataKind.Boolean:
                    if (ValueParser.TryParseBool(v, out var b)) keys[r] = b ? "true" : "false";
                    else ok = false;
                    break;
                default:
                    keys[r] = Spaces().Replace(text, " ").ToLowerInvariant();
                    break;
            }
            if (!ok)
            {
                invalid++;
                if (invalidExamples.Count < 5 && !invalidExamples.Contains(text)) invalidExamples.Add(text);
                keys[r] = Spaces().Replace(text, " ").ToLowerInvariant();
            }
        }

        // Distinct values and top values use the exact (trimmed) text.
        var exact = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in present)
        {
            var t = kind == DataKind.Text || keys[r] is null ? display[r]! : keys[r]!;
            exact[t] = exact.GetValueOrDefault(t) + 1;
        }
        var distinct = exact.Count;

        var topSource = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var r in present)
        {
            var label = display[r]!;
            if (kind == DataKind.Number && numbers[r] is { } num) label = NumberFormat.Full(num);
            if (kind == DataKind.Date && dates[r] is { } dd) label = ValueParser.Text(dd);
            if (kind == DataKind.Boolean && keys[r] is { } bk && (bk == "true" || bk == "false")) label = bk == "true" ? "Yes" : "No";
            topSource[label] = topSource.GetValueOrDefault(label) + 1;
        }
        var top = topSource.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(12)
            .Select(kv => new ValueCount(kv.Key, kv.Value, kv.Value / p)).ToList();

        string? currency = currencyVotes.Count == 0 ? null : currencyVotes.OrderByDescending(kv => kv.Value).First().Key;
        // Indian pay and money terms in the header imply rupees even when the cells carry no symbol.
        currency ??= RupeeNameRegex().IsMatch(name) ? "₹" : null;
        NumericStats? numeric = kind == DataKind.Number ? NumericStatsOf(numbers) : null;
        DateStats? dateStats = kind == DataKind.Date ? DateStatsOf(dates, order, today) : null;
        TextStats? textStats = kind == DataKind.Text ? TextStatsOf(raw, present, display, keys) : null;

        var role = DecideRole(name, kind, present.Count, distinct, numeric, dateStats, display, present, percentHints, currency, numbers);
        var duplicateIds = role == ColumnRole.Identifier ? present.Count - distinct : 0;

        return new ColumnProfile
        {
            Name = name,
            Index = index,
            Kind = kind,
            Role = role,
            Rows = n,
            Missing = missing,
            Placeholders = placeholders,
            PlaceholderExamples = placeholderExamples.ToList(),
            Distinct = distinct,
            Invalid = invalid,
            InvalidExamples = invalidExamples,
            DuplicateIds = duplicateIds,
            NumberLikeShare = numberHits / p,
            Currency = role == ColumnRole.Currency ? currency : null,
            TopValues = top,
            Numeric = numeric,
            Dates = dateStats,
            Text = textStats,
            Numbers = numbers,
            DateValues = dates,
            Keys = keys,
            Display = display,
        };
    }

    private static ColumnRole DecideRole(string name, DataKind kind, int present, int distinct, NumericStats? numeric, DateStats? dates,
        string?[] display, List<int> presentRows, int percentHints, string? currency, double?[] numbers)
    {
        if (present == 0) return ColumnRole.Empty;
        if (distinct == 1 && present > 1) return ColumnRole.Constant;
        var unique = distinct / (double)present;
        var idName = IdNameRegex().IsMatch(name.Trim());

        switch (kind)
        {
            case DataKind.Boolean:
                return ColumnRole.Flag;
            case DataKind.Date:
                return dates!.HasTime ? ColumnRole.Timestamp : ColumnRole.Date;
            case DataKind.Number:
            {
                var s = numeric!;
                if (s.AllIntegers && idName && unique >= 0.9) return ColumnRole.Identifier;
                if (s.AllIntegers && unique >= 0.999 && present >= 20 && s.Max - s.Min + 1 <= present * 1.05 && !MoneyNameRegex().IsMatch(name))
                    return ColumnRole.Identifier; // a running number
                if (distinct <= 2 && s.Min >= 0 && s.Max <= 1 && s.AllIntegers) return ColumnRole.Flag;
                if (percentHints >= present * 0.5 || (PercentNameRegex().IsMatch(name) && s.Min >= -100 && s.Max <= 100 && !MoneyNameRegex().IsMatch(name)))
                    return ColumnRole.Percentage;
                if (currency is not null || MoneyNameRegex().IsMatch(name)) return ColumnRole.Currency;
                return ColumnRole.Measure;
            }
            case DataKind.Text:
            {
                var sample = presentRows.Take(500).Select(r => display[r]!).ToList();
                double Share(Func<string, bool> test) => sample.Count(test) / (double)sample.Count;
                if (Share(v => EmailRegex().IsMatch(v)) >= 0.8) return ColumnRole.Email;
                if (Share(v => UrlRegex().IsMatch(v)) >= 0.8) return ColumnRole.Url;
                if (Share(v => PhoneRegex().IsMatch(v) && v.Count(char.IsDigit) is >= 8 and <= 15) >= 0.8) return ColumnRole.Phone;
                var avgLen = sample.Average(v => v.Length);
                var noSpaces = Share(v => !v.Contains(' '));
                if (present >= 10 && ((idName && unique >= 0.8) || (unique >= 0.95 && avgLen <= 24 && noSpaces >= 0.9 && sample.Any(v => v.Any(char.IsDigit)))))
                    return ColumnRole.Identifier;
                if (avgLen >= 35 && Share(v => v.Contains(' ')) >= 0.6) return ColumnRole.FreeText;
                if (distinct <= 50 || (distinct <= 500 && unique <= 0.2)) return ColumnRole.Category;
                if (unique >= 0.5 && Share(v => v.Contains(' ')) >= 0.5) return ColumnRole.FreeText;
                return ColumnRole.Code;
            }
            default:
                return ColumnRole.Code;
        }
    }

    internal static NumericStats NumericStatsOf(double?[] values)
    {
        var xs = values.Where(v => v.HasValue).Select(v => v!.Value).ToArray();
        Array.Sort(xs);
        var count = xs.Length;
        var sum = xs.Sum();
        var mean = sum / count;
        var variance = count > 1 ? xs.Sum(x => (x - mean) * (x - mean)) / (count - 1) : 0;
        var sd = Math.Sqrt(variance);
        var skew = sd > 0 && count > 2 ? xs.Sum(x => Math.Pow((x - mean) / sd, 3)) / count : 0;
        var q1 = Quantile(xs, 0.25);
        var q3 = Quantile(xs, 0.75);
        var iqr = q3 - q1;

        double lower = double.NegativeInfinity, upper = double.PositiveInfinity, lower3 = double.NegativeInfinity, upper3 = double.PositiveInfinity;
        var outliers = 0;
        var extreme = 0;
        var examples = new List<double>();
        if (iqr > 0)
        {
            lower = q1 - 1.5 * iqr;
            upper = q3 + 1.5 * iqr;
            lower3 = q1 - 3 * iqr;
            upper3 = q3 + 3 * iqr;
            foreach (var x in xs)
            {
                if (x < lower || x > upper) outliers++;
                if (x < lower3 || x > upper3) extreme++;
            }
            examples = xs.Where(x => x < lower3 || x > upper3)
                .OrderByDescending(x => Math.Abs(x - Quantile(xs, 0.5))).Take(5).ToList();
        }

        // Histogram over the body of the data; extreme outliers would squash every bar into one.
        var lo = xs.FirstOrDefault(x => x >= lower3);
        var hi = xs.LastOrDefault(x => x <= upper3);
        if (extreme == 0) { lo = xs[0]; hi = xs[^1]; }
        var bins = new List<HistogramBin>();
        var body = xs.Where(x => x >= lo && x <= hi).ToArray();
        var allInt = xs.All(x => Math.Abs(x - Math.Round(x)) < 1e-9);
        if (body.Length > 0 && hi > lo)
        {
            var distinctBody = body.Distinct().Count();
            int k;
            if (allInt && hi - lo + 1 <= 30) k = (int)(hi - lo + 1);
            else
            {
                var fd = 2 * iqr / Math.Cbrt(body.Length);
                k = fd > 0 ? (int)Math.Ceiling((hi - lo) / fd) : 20;
                k = Math.Clamp(k, 8, 30);
                k = Math.Min(k, Math.Max(distinctBody, 1));
            }
            var width = (hi - lo) / k;
            if (allInt && hi - lo + 1 <= 30) width = 1;
            var counts = new int[k];
            foreach (var x in body)
            {
                var i = (int)((x - lo) / width);
                if (i >= k) i = k - 1;
                if (i < 0) i = 0;
                counts[i]++;
            }
            for (var i = 0; i < k; i++)
            {
                var a = lo + i * width;
                var b = allInt && width == 1 ? a : lo + (i + 1) * width;
                bins.Add(new HistogramBin(a, b, counts[i]));
            }
        }
        else if (body.Length > 0)
        {
            bins.Add(new HistogramBin(lo, hi, body.Length));
        }

        return new NumericStats
        {
            Min = xs[0], Max = xs[^1], Mean = mean, Median = Quantile(xs, 0.5), StdDev = sd, Q1 = q1, Q3 = q3, Sum = sum,
            Skewness = skew, Zeros = xs.Count(x => x == 0), Negatives = xs.Count(x => x < 0), AllIntegers = allInt,
            LowerFence = lower, UpperFence = upper, Outliers = outliers, ExtremeOutliers = extreme, OutlierExamples = examples,
            Histogram = bins,
        };
    }

    /// <summary>Linear-interpolation quantile of sorted values.</summary>
    internal static double Quantile(double[] sorted, double q)
    {
        if (sorted.Length == 0) return double.NaN;
        if (sorted.Length == 1) return sorted[0];
        var pos = (sorted.Length - 1) * q;
        var i = (int)Math.Floor(pos);
        var frac = pos - i;
        return i + 1 < sorted.Length ? sorted[i] + (sorted[i + 1] - sorted[i]) * frac : sorted[i];
    }

    /// <summary>
    /// The dates that describe the period the file covers. A few future or 1900-style dates are
    /// typing errors; leaving them out stops them stretching the range and faking empty months.
    /// </summary>
    internal static List<DateTime> CoreDates(List<DateTime> xs, DateTime today)
    {
        bool Odd(DateTime d) => d.Date > today.Date.AddDays(1) || d.Year < 1950;
        var odd = xs.Count(Odd);
        return odd > 0 && odd <= xs.Count * 0.05 ? xs.Where(d => !Odd(d)).ToList() : xs;
    }

    private static DateStats DateStatsOf(DateTime?[] values, DateOrderDetection order, DateTime today)
    {
        var xs = values.Where(v => v.HasValue).Select(v => v!.Value).ToList();
        var core = CoreDates(xs, today);
        var byMonth = core.GroupBy(d => new DateTime(d.Year, d.Month, 1)).OrderBy(g => g.Key)
            .Select(g => new MonthCount(g.Key, g.Count())).ToList();
        var empty = new List<DateTime>();
        if (byMonth.Count > 1)
        {
            var have = byMonth.Select(m => m.Month).ToHashSet();
            var first = byMonth[0].Month;
            var last = byMonth[^1].Month;
            // Long gaps across decades are about bad dates, not empty months; cap the scan.
            var months = (last.Year - first.Year) * 12 + last.Month - first.Month;
            if (months <= 240)
                for (var m = first; m <= last; m = m.AddMonths(1))
                    if (!have.Contains(m)) empty.Add(m);
        }
        return new DateStats
        {
            Min = xs.Min(),
            Max = xs.Max(),
            CoreMin = core.Min(),
            CoreMax = core.Max(),
            HasTime = xs.Any(d => d.TimeOfDay != TimeSpan.Zero),
            FutureCount = xs.Count(d => d.Date > today.Date.AddDays(1)),
            VeryOldCount = xs.Count(d => d.Year < 1950),
            WeekendShare = xs.Count(d => d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) / (double)xs.Count,
            OrderUsed = order.Order,
            OrderAmbiguous = order.Ambiguous && order.HasNumericDates,
            OrderMixed = order.Mixed,
            HasNumericDates = order.HasNumericDates,
            ByMonth = byMonth,
            EmptyMonths = empty,
        };
    }

    private static TextStats TextStatsOf(object?[] raw, List<int> present, string?[] display, string?[] keys)
    {
        var lengths = present.Select(r => display[r]!.Length).ToList();
        var spaces = present.Count(r => raw[r] is string s && s.Length != s.Trim().Length);

        var groups = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        foreach (var r in present)
        {
            var key = keys[r]!;
            var spelling = raw[r] is string s ? s : display[r]!;
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new Dictionary<string, int>(StringComparer.Ordinal);
            g[spelling] = g.GetValueOrDefault(spelling) + 1;
        }

        var variants = new List<VariantGroup>();
        if (groups.Count <= 2000)
        {
            foreach (var (_, g) in groups)
            {
                // Spellings that only differ by surrounding spaces count as one visible variant each.
                var visible = g.Keys.Select(k => k.Trim()).Distinct(StringComparer.Ordinal).Count();
                if (g.Count < 2 || (visible < 2 && g.Keys.All(k => k == k.Trim()))) continue;
                var canonical = g.OrderByDescending(kv => kv.Value).First().Key.Trim();
                var rows = g.Sum(kv => kv.Value);
                var minority = rows - g.Max(kv => kv.Value);
                variants.Add(new VariantGroup(canonical, g.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList(), minority));
            }
        }
        variants = variants.OrderByDescending(v => v.Rows).ToList();

        return new TextStats
        {
            MinLength = lengths.Min(),
            MaxLength = lengths.Max(),
            AvgLength = lengths.Average(),
            LeadingTrailingSpaces = spaces,
            Variants = variants.Take(20).ToList(),
            VariantRows = variants.Sum(v => v.Rows),
        };
    }
}
