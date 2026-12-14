using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Sample;

/// <summary>One made-up incident, before it is written in a tool's export format.</summary>
public sealed record SampleIncident(
    int Seq,
    DateTime Opened,
    Priority Priority,
    string State,
    string Category,
    string Group,
    string Service,
    string Channel,
    string ShortDescription,
    string Caller,
    DateTime? Responded,
    DateTime? Resolved,
    DateTime? Closed,
    int ReopenCount,
    int ReassignmentCount,
    bool? MadeSla);

/// <summary>
/// Generates realistic but entirely fictional incident data: invented services,
/// teams and example.com callers. Same seed, same file. A handful of rows are
/// deliberately broken so the data-quality checks have something to show.
/// </summary>
public static class SampleDataGenerator
{
    private sealed record CategoryDef(string Name, double Weight, string[] Groups, string[] Services, string[] Descriptions, double Speed);

    private static readonly CategoryDef[] Categories =
    [
        new("Software", 26, ["Application Support", "Service Desk"], ["CRM", "Payroll Portal", "Expenses App", "HR Self-Service"],
            ["Application error on save", "Page loads slowly", "Report won't export", "Can't submit form", "Licence expired message"], 1.15),
        new("Access & Identity", 18, ["Identity & Access", "Service Desk"], ["Single Sign-On", "VPN", "HR Self-Service"],
            ["Password reset", "Account locked", "Need access to shared folder", "MFA prompt not arriving", "New starter access"], 0.7),
        new("Hardware", 14, ["Desktop Support"], ["Laptop Fleet", "Meeting Rooms"],
            ["Laptop won't boot", "Docking station not detected", "Screen flickering", "Keyboard faulty", "Meeting room display dead"], 1.3),
        new("Network", 12, ["Network Operations"], ["Wi-Fi", "VPN", "Office LAN"],
            ["Wi-Fi drops every few minutes", "VPN disconnects", "No network on floor 3", "Slow internet", "Can't reach intranet"], 1.4),
        new("Email & Collaboration", 12, ["Collaboration Services", "Service Desk"], ["Email", "Video Meetings", "File Sharing"],
            ["Mailbox full", "Emails stuck in outbox", "Can't join video call", "Shared calendar missing", "Sync error"], 0.9),
        new("Printing", 7, ["Desktop Support", "Service Desk"], ["Print Service"],
            ["Printer offline", "Print jobs stuck", "Scanner not emailing", "Toner low warning"], 0.8),
        new("Telephony", 5, ["Unified Comms"], ["Contact Centre Telephony", "Desk Phones"],
            ["No dial tone", "Calls dropping", "Voicemail not working", "Softphone won't sign in"], 1.2),
        new("Database", 6, ["Database Services", "Application Support"], ["Data Warehouse", "CRM"],
            ["Overnight load failed", "Query timing out", "Report data missing", "Replication lag"], 1.5),
    ];

    private static readonly (string name, double weight)[] Channels =
        [("Self-service portal", 44), ("Email", 24), ("Phone", 20), ("Chat", 9), ("Monitoring alert", 3)];

    private static readonly (Priority p, double weight)[] Priorities =
        [(Priority.P1, 2), (Priority.P2, 9), (Priority.P3, 46), (Priority.P4, 38), (Priority.P5, 5)];

    public static IReadOnlyList<SampleIncident> Generate(int seed = 2026, DateTime? from = null, DateTime? to = null, double dailyVolume = 12)
    {
        var rng = new Random(seed);
        var start = from ?? new DateTime(2026, 6, 1);
        var end = to ?? new DateTime(2026, 12, 1); // exclusive
        var asOf = end;
        var settings = new ReportSettings();
        var clock = new SlaClock(settings.BusinessHours);
        var list = new List<SampleIncident>();
        var seq = 10001;

        for (var day = start; day < end; day = day.AddDays(1))
        {
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var seasonal = day.Month == 9 ? 1.25 : day.Month == 8 ? 0.85 : 1.0; // September return-to-office bump.
            var mean = (weekend ? dailyVolume * 0.2 : dailyVolume) * seasonal;
            if (day >= new DateTime(2026, 10, 12) && day < new DateTime(2026, 10, 17)) mean *= 1.6; // A rough week after a change.
            var count = Poisson(rng, mean);

            for (var i = 0; i < count; i++)
            {
                var cat = Pick(rng, Categories, c => c.Weight);
                var priority = Pick(rng, Priorities, p => p.weight).p;
                var group = cat.Groups[rng.NextDouble() < 0.75 ? 0 : rng.Next(cat.Groups.Length)];
                var channel = priority == Priority.P1 && rng.NextDouble() < 0.5 ? "Monitoring alert" : Pick(rng, Channels, c => c.weight).name;

                var hour = weekend || rng.NextDouble() < 0.08 ? rng.NextDouble() * 24 : Math.Clamp(Normal(rng, 11.5, 2.4), 7, 19.5);
                var opened = day.AddHours(hour).AddSeconds(rng.Next(60));
                var target = settings.TargetFor(priority)!;

                // First response.
                var responseMedianH = priority switch { Priority.P1 => 0.08, Priority.P2 => 0.2, Priority.P3 => 0.6, Priority.P4 => 2.2, _ => 5 };
                var responseH = LogNormal(rng, responseMedianH, 0.8);
                var responded = target.TwentyFourSeven ? opened.AddHours(responseH) : AddBusinessHours(clock, opened, responseH);

                // Resolution.
                var hops = Pick(rng, new[] { (0, 62.0), (1, 25.0), (2, 9.0), (3, 3.0), (4, 1.0) }, h => h.Item2).Item1;
                var resolutionMedianH = priority switch { Priority.P1 => 1.9, Priority.P2 => 3.8, Priority.P3 => 7.5, Priority.P4 => 12, _ => 22 };
                var groupSpeed = group switch { "Service Desk" => 0.6, "Network Operations" => 1.25, "Database Services" => 1.3, _ => 1.0 };
                var resolutionH = LogNormal(rng, resolutionMedianH * cat.Speed * groupSpeed * Math.Pow(1.3, hops), 0.85);
                var resolved = target.TwentyFourSeven ? opened.AddHours(resolutionH) : AddBusinessHours(clock, opened, resolutionH);
                if (resolved < responded) responded = opened.AddMinutes((resolved - opened).TotalMinutes * 0.3);

                var reopen = rng.NextDouble() < 0.045 ? (rng.NextDouble() < 0.85 ? 1 : 2) : 0;
                if (reopen > 0) resolved = resolved.AddHours(LogNormal(rng, 20, 0.6));

                var cancelled = rng.NextDouble() < 0.015;
                string state;
                DateTime? resolvedAt = null, closedAt = null, respondedAt = responded <= asOf ? responded : null;
                bool? madeSla;
                if (cancelled)
                {
                    state = "Canceled";
                    closedAt = opened.AddHours(LogNormal(rng, 3, 0.7));
                    if (closedAt > asOf) closedAt = null;
                    madeSla = null;
                }
                else if (resolved <= asOf)
                {
                    resolvedAt = resolved;
                    var autoClose = resolved.AddDays(3);
                    closedAt = autoClose <= asOf ? autoClose : null;
                    state = closedAt is null ? "Resolved" : "Closed";
                    madeSla = clock.Elapsed(opened, resolved, target.TwentyFourSeven).TotalHours <= target.ResolutionHours;
                }
                else
                {
                    state = rng.NextDouble() < 0.25 ? "On Hold" : respondedAt is null ? "New" : "In Progress";
                    madeSla = clock.Elapsed(opened, asOf, target.TwentyFourSeven).TotalHours <= target.ResolutionHours;
                }

                list.Add(new SampleIncident(
                    seq++, opened, priority, state, cat.Name, group,
                    cat.Services[rng.Next(cat.Services.Length)], channel,
                    cat.Descriptions[rng.Next(cat.Descriptions.Length)],
                    $"user{rng.Next(1, 900):000}@example.com",
                    respondedAt, resolvedAt, closedAt, reopen, hops, madeSla));
            }
        }
        return list;
    }

    // ---------- writers ----------

    /// <summary>
    /// CSV with ITSM-style headers and UK day-first dates. Seven rows are broken on
    /// purpose (missing date, duplicate IDs, resolved before opened, blank priority).
    /// </summary>
    public static void WriteCsv(IReadOnlyList<SampleIncident> incidents, string path)
    {
        var inv = CultureInfo.InvariantCulture;
        string D(DateTime? d) => d?.ToString("dd/MM/yyyy HH:mm:ss", inv) ?? "";
        string Q(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        string P(Priority p) => p switch
        {
            Priority.P1 => "1 - Critical", Priority.P2 => "2 - High", Priority.P3 => "3 - Moderate", Priority.P4 => "4 - Low", _ => "5 - Planning",
        };

        var sb = new StringBuilder();
        sb.AppendLine("number,opened_at,priority,state,category,assignment_group,business_service,contact_type,short_description,caller_id,u_first_response,resolved_at,closed_at,reopen_count,reassignment_count,made_sla");
        for (var i = 0; i < incidents.Count; i++)
        {
            var x = incidents[i];
            var number = $"INC{x.Seq:0000000}";
            var opened = D(x.Opened);
            var priority = P(x.Priority);
            var resolved = D(x.Resolved);

            // Deliberate data-quality problems, at fixed positions so the demo is repeatable.
            if (i is 140 or 905) opened = "";
            if (i is 333) number = $"INC{incidents[332].Seq:0000000}";
            if (i is 1201) number = $"INC{incidents[1200].Seq:0000000}";
            if (i is 512 && x.Resolved is not null) resolved = D(x.Opened.AddHours(-5));
            if (i is 77 or 780) priority = "";

            sb.Append(number).Append(',').Append(opened).Append(',').Append(priority).Append(',').Append(x.State).Append(',')
              .Append(Q(x.Category)).Append(',').Append(Q(x.Group)).Append(',').Append(Q(x.Service)).Append(',').Append(Q(x.Channel)).Append(',')
              .Append(Q(x.ShortDescription)).Append(',').Append(x.Caller).Append(',').Append(D(x.Responded)).Append(',')
              .Append(resolved).Append(',').Append(D(x.Closed)).Append(',').Append(x.ReopenCount).Append(',').Append(x.ReassignmentCount).Append(',')
              .Append(x.MadeSla switch { true => "true", false => "false", null => "" })
              .AppendLine();
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>
    /// .xlsx with a different tool's wording (issue keys, Highest..Lowest, a
    /// "SLA breached" flag), to show the auto-mapping copes with other exports.
    /// </summary>
    public static void WriteXlsx(IReadOnlyList<SampleIncident> incidents, string path)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Incidents");
        string[] headers = ["Issue key", "Created", "Priority", "Status", "Request type", "Team", "Component", "Source", "Summary", "Reporter",
            "First response", "Resolved", "Closed date", "Times reopened", "Team hops", "SLA breached"];
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];

        for (var i = 0; i < incidents.Count; i++)
        {
            var x = incidents[i];
            var r = i + 2;
            ws.Cell(r, 1).Value = $"ITSD-{x.Seq - 9000}";
            ws.Cell(r, 2).Value = x.Opened;
            ws.Cell(r, 3).Value = x.Priority switch { Priority.P1 => "Highest", Priority.P2 => "High", Priority.P3 => "Medium", Priority.P4 => "Low", _ => "Lowest" };
            ws.Cell(r, 4).Value = x.State switch { "New" => "Open", "On Hold" => "Waiting for support", "Canceled" => "Cancelled", var s => s };
            ws.Cell(r, 5).Value = x.Category;
            ws.Cell(r, 6).Value = x.Group;
            ws.Cell(r, 7).Value = x.Service;
            ws.Cell(r, 8).Value = x.Channel;
            ws.Cell(r, 9).Value = x.ShortDescription;
            ws.Cell(r, 10).Value = x.Caller;
            if (x.Responded is { } rs) ws.Cell(r, 11).Value = rs;
            if (x.Resolved is { } rv) ws.Cell(r, 12).Value = rv;
            if (x.Closed is { } cl) ws.Cell(r, 13).Value = cl;
            ws.Cell(r, 14).Value = x.ReopenCount;
            ws.Cell(r, 15).Value = x.ReassignmentCount;
            if (x.MadeSla is { } met) ws.Cell(r, 16).Value = met ? "No" : "Yes";
        }
        foreach (var c in new[] { 2, 11, 12, 13 }) ws.Column(c).Style.DateFormat.Format = "dd/mm/yyyy hh:mm";
        ws.Range(1, 1, incidents.Count + 1, headers.Length).CreateTable("Incidents");
        ws.Columns().AdjustToContents(1, 200);
        wb.SaveAs(path);
    }

    // ---------- maths ----------

    private static DateTime AddBusinessHours(SlaClock clock, DateTime from, double hours)
    {
        // Walk forward in 15-minute steps through business time; fine for sample sizes.
        var remaining = TimeSpan.FromHours(hours);
        var t = from;
        var step = TimeSpan.FromMinutes(15);
        var guard = 0;
        while (remaining > TimeSpan.Zero && guard++ < 200_000)
        {
            var next = t + step;
            var worked = clock.Elapsed(t, next, twentyFourSeven: false);
            if (worked >= remaining)
            {
                // If this step starts outside business hours, skip its non-working lead-in first.
                var idle = step - worked;
                var leadIn = idle > TimeSpan.Zero && clock.Elapsed(t, t + idle, twentyFourSeven: false) == TimeSpan.Zero ? idle : TimeSpan.Zero;
                return t + leadIn + remaining;
            }
            remaining -= worked;
            t = next;
        }
        return t;
    }

    private static T Pick<T>(Random rng, IReadOnlyList<T> items, Func<T, double> weight)
    {
        var total = items.Sum(weight);
        var x = rng.NextDouble() * total;
        foreach (var item in items)
        {
            x -= weight(item);
            if (x <= 0) return item;
        }
        return items[^1];
    }

    private static double Normal(Random rng, double mean, double sd)
    {
        var u1 = 1.0 - rng.NextDouble();
        var u2 = rng.NextDouble();
        return mean + sd * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static double LogNormal(Random rng, double median, double sigma) => median * Math.Exp(Normal(rng, 0, sigma));

    private static int Poisson(Random rng, double lambda)
    {
        var l = Math.Exp(-lambda);
        var k = 0;
        var p = 1.0;
        do { k++; p *= rng.NextDouble(); } while (p > l);
        return k - 1;
    }
}
