using System.Globalization;
using System.Text.RegularExpressions;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Parsing;

/// <summary>Turns tool-specific wording into the app's normalised values.</summary>
public static partial class ValueParsers
{
    [GeneratedRegex(@"^(?:p|sev(?:erity)?|s|priority|prio)?\s*[-:]?\s*([1-5])(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex PriorityNumber();

    public static Priority ParsePriority(object? value)
    {
        if (value is null) return Priority.Unknown;
        if (value is double d && d is >= 1 and <= 5 && Math.Abs(d - Math.Round(d)) < 1e-9) return (Priority)(int)d;

        var s = value.ToString()!.Trim().ToLowerInvariant();
        if (s.Length == 0) return Priority.Unknown;

        var m = PriorityNumber().Match(s);
        if (m.Success) return (Priority)int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);

        // Word scales: ITIL (Critical..Planning) and Jira (Highest..Lowest).
        if (s.Contains("critical") || s.Contains("highest") || s.Contains("urgent") || s.Contains("blocker")) return Priority.P1;
        if (s.Contains("high") || s.Contains("major")) return Priority.P2;
        if (s.Contains("moderate") || s.Contains("medium") || s.Contains("normal")) return Priority.P3;
        if (s.Contains("lowest") || s.Contains("planning") || s.Contains("trivial")) return Priority.P5;
        if (s.Contains("low") || s.Contains("minor")) return Priority.P4;

        return Priority.Unknown;
    }

    public static TicketStatus ParseStatus(object? value)
    {
        var s = value?.ToString()?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(s)) return TicketStatus.Unknown;
        if (s.Contains("cancel") || s.Contains("withdrawn") || s.Contains("duplicate") || s.Contains("rejected")) return TicketStatus.Cancelled;
        if (s.Contains("closed") || s.Contains("done") || s.Contains("complete")) return TicketStatus.Closed;
        if (s.Contains("resolved") || s.Contains("solved") || s.Contains("fixed")) return TicketStatus.Resolved;
        if (s.Contains("hold") || s.Contains("pending") || s.Contains("awaiting") || s.Contains("waiting") || s.Contains("suspend")) return TicketStatus.OnHold;
        if (s.Contains("new") || s.Contains("open") || s.Contains("progress") || s.Contains("assigned") || s.Contains("active") || s.Contains("queued") || s.Contains("to do") || s.Contains("todo")) return TicketStatus.Open;
        return TicketStatus.Unknown;
    }

    public static int? ParseInt(object? value)
    {
        switch (value)
        {
            case null: return null;
            case double d: return (int)Math.Round(d);
            case int i: return i;
            case bool b: return b ? 1 : 0;
        }
        var s = value.ToString()!.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return n;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return (int)Math.Round(f);
        var lower = s.ToLowerInvariant();
        if (lower is "yes" or "true" or "y") return 1;
        if (lower is "no" or "false" or "n") return 0;
        return null;
    }

    public static bool? ParseFlag(object? value)
    {
        switch (value)
        {
            case null: return null;
            case bool b: return b;
            case double d: return d != 0;
        }
        var s = value.ToString()!.Trim().ToLowerInvariant();
        return s switch
        {
            "true" or "yes" or "y" or "1" or "met" or "achieved" or "within sla" or "within" or "pass" or "passed" => true,
            "false" or "no" or "n" or "0" or "breached" or "missed" or "not met" or "fail" or "failed" or "breach" => false,
            _ => null,
        };
    }

    public static string Text(object? value) => value switch
    {
        null => "",
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        double d => d.ToString(CultureInfo.InvariantCulture),
        _ => value.ToString()?.Trim() ?? "",
    };
}
