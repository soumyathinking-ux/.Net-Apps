using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Models;

namespace ItilReportBuilder.Core.Parsing;

public sealed record ImportResult(IReadOnlyList<Ticket> Tickets, DataQualityReport Quality);

/// <summary>
/// Applies a column mapping to a raw table and returns clean tickets. Bad rows
/// are skipped or repaired, and every decision is counted in the data-quality report.
/// </summary>
public static class TicketNormalizer
{
    public static ImportResult Normalize(RawTable table, ColumnMapping mapping)
    {
        var missing = mapping.MissingRequired();
        if (missing.Count > 0)
            throw new InvalidOperationException("Map these required fields first: " + string.Join(", ", missing.Select(f => TicketFields.Info(f).DisplayName)));

        var quality = new DataQualityReport { SourceRows = table.RowCount };
        var index = new Dictionary<TicketField, int>();
        foreach (var (field, column) in mapping.Columns)
        {
            var i = ColumnAutoMapper.IndexOf(table, column);
            if (i < 0) throw new InvalidOperationException($"Column '{column}' isn't in the file.");
            index[field] = i;
        }

        var order = mapping.DateOrder;
        if (order == DateOrder.Auto)
        {
            var dateValues = new[] { TicketField.Opened, TicketField.Responded, TicketField.Resolved, TicketField.Closed }
                .Where(index.ContainsKey)
                .SelectMany(f => table.Sample(index[f], 1000));
            var detection = DateParser.DetectOrder(dateValues);
            order = detection.Order;
            if (detection.Ambiguous)
                quality.Add(IssueSeverity.Warning, $"Dates like 03/04 could be read either way; read as {(order == DateOrder.DayFirst ? "day/month" : "month/day")}. Change the date order on the mapping screen if that's wrong.", count: 0);
            quality.DateOrderUsed = detection.HasNumericDates ? (order == DateOrder.DayFirst ? "Day first (detected)" : "Month first (detected)") : "ISO or Excel dates";
        }
        else
        {
            quality.DateOrderUsed = order == DateOrder.DayFirst ? "Day first (chosen)" : "Month first (chosen)";
        }

        object? Get(object?[] row, TicketField f) => index.TryGetValue(f, out var i) && i < row.Length ? row[i] : null;

        DateTime? Date(object?[] row, TicketField f, int rowNumber)
        {
            var v = Get(row, f);
            if (v is null || (v is string s && string.IsNullOrWhiteSpace(s))) return null;
            if (DateParser.TryParse(v, order, out var d)) return d;
            quality.Add(IssueSeverity.Warning, $"Unreadable {TicketFields.Info(f).DisplayName} date, left blank", rowNumber);
            return null;
        }

        var tickets = new List<Ticket>(table.RowCount);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleanRows = 0;

        for (var r = 0; r < table.RowCount; r++)
        {
            var row = table.Rows[r];
            var rowNumber = r + 2; // Header is row 1.
            var warningsBefore = TotalCount(quality);

            var id = ValueParsers.Text(Get(row, TicketField.Id));
            if (id.Length == 0)
            {
                quality.Add(IssueSeverity.Error, "No ticket ID, row skipped", rowNumber);
                continue;
            }
            if (!seen.Add(id))
            {
                quality.Add(IssueSeverity.Error, "Duplicate ticket ID, later row skipped", rowNumber);
                continue;
            }

            var openedRaw = Get(row, TicketField.Opened);
            if (!DateParser.TryParse(openedRaw, order, out var opened))
            {
                quality.Add(IssueSeverity.Error, openedRaw is null ? "No opened date, row skipped" : "Unreadable opened date, row skipped", rowNumber);
                continue;
            }

            var priority = ValueParsers.ParsePriority(Get(row, TicketField.Priority));
            if (priority == Priority.Unknown)
                quality.Add(IssueSeverity.Warning, "Priority not recognised, shown as Unknown and left out of SLA", rowNumber);

            var status = mapping.IsMapped(TicketField.Status) ? ValueParsers.ParseStatus(Get(row, TicketField.Status)) : TicketStatus.Unknown;
            if (mapping.IsMapped(TicketField.Status) && status == TicketStatus.Unknown && Get(row, TicketField.Status) is not null)
                quality.Add(IssueSeverity.Info, "Status not recognised, treated from its dates", rowNumber);

            var responded = Date(row, TicketField.Responded, rowNumber);
            var resolved = Date(row, TicketField.Resolved, rowNumber);
            var closed = Date(row, TicketField.Closed, rowNumber);

            if (responded is { } rs && rs < opened)
            {
                quality.Add(IssueSeverity.Warning, "First response before opened time, response ignored", rowNumber);
                responded = null;
            }
            if (resolved is { } rv && rv < opened)
            {
                quality.Add(IssueSeverity.Warning, "Resolved before opened time, resolution ignored", rowNumber);
                resolved = null;
            }
            if (closed is { } cl && cl < opened)
            {
                quality.Add(IssueSeverity.Warning, "Closed before opened time, closure ignored", rowNumber);
                closed = null;
            }

            // Fill status from dates when the file has no status column.
            if (status == TicketStatus.Unknown)
                status = closed is not null ? TicketStatus.Closed : resolved is not null ? TicketStatus.Resolved : TicketStatus.Open;

            if (status is TicketStatus.Resolved or TicketStatus.Closed && resolved is null && closed is null)
                quality.Add(IssueSeverity.Warning, "Marked resolved or closed but has no resolved/closed time, left out of resolution KPIs", rowNumber);
            if (status is TicketStatus.Open or TicketStatus.OnHold && (resolved is not null || closed is not null))
            {
                quality.Add(IssueSeverity.Info, "Still open but has a resolved/closed time (likely reopened), treated as open", rowNumber);
                resolved = null;
                closed = null;
            }

            bool? sla = null;
            if (mapping.IsMapped(TicketField.SlaMet))
            {
                sla = ValueParsers.ParseFlag(Get(row, TicketField.SlaMet));
                if (sla is { } flag && mapping.SlaColumnIsBreachFlag) sla = !flag;
            }

            tickets.Add(new Ticket
            {
                Id = id,
                Opened = opened,
                Priority = priority,
                Status = status,
                Category = Label(Get(row, TicketField.Category)),
                AssignmentGroup = Label(Get(row, TicketField.AssignmentGroup)),
                Service = Label(Get(row, TicketField.Service)),
                Channel = Label(Get(row, TicketField.Channel)),
                Responded = responded,
                Resolved = resolved,
                Closed = closed,
                ReopenCount = ValueParsers.ParseInt(Get(row, TicketField.ReopenCount)),
                ReassignmentCount = ValueParsers.ParseInt(Get(row, TicketField.ReassignmentCount)),
                SlaMetFromFile = sla,
                SourceRow = rowNumber,
            });

            if (TotalCount(quality) == warningsBefore) cleanRows++;
        }

        quality.ImportedRows = tickets.Count;
        quality.Score = table.RowCount == 0 ? 0 : Math.Round(100.0 * cleanRows / table.RowCount, 1);
        if (tickets.Count == 0)
            quality.Add(IssueSeverity.Error, "No rows could be imported. Check the column mapping and date order.", count: 0);
        return new ImportResult(tickets, quality);
    }

    private static int TotalCount(DataQualityReport q) => q.ProblemCount;

    private static string Label(object? value)
    {
        var s = ValueParsers.Text(value);
        return s.Length == 0 ? "(blank)" : s;
    }
}
