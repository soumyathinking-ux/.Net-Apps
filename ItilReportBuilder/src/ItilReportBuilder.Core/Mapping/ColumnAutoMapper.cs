using System.Text;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Mapping;

public sealed record FieldSuggestion(TicketField Field, string? Column, double Confidence);

public sealed record AutoMapResult(ColumnMapping Mapping, IReadOnlyList<FieldSuggestion> Suggestions, DateOrderDetection DateOrder);

/// <summary>
/// Guesses which column is which from header names (common names used by
/// ITSM tools and spreadsheets) and checks date columns really hold dates.
/// </summary>
public static class ColumnAutoMapper
{
    // Normalised names: lower case, letters and digits only.
    private static readonly Dictionary<TicketField, string[]> Synonyms = new()
    {
        [TicketField.Id] = ["number", "incidentnumber", "incidentid", "ticketid", "ticketnumber", "ticketno", "id", "issuekey", "key", "ref", "reference", "referencenumber", "caseid", "casenumber", "requestid", "incident", "ticket", "incidentref"],
        [TicketField.Opened] = ["openedat", "opened", "opendate", "openeddate", "openedon", "created", "createdat", "createddate", "createdon", "syscreatedon", "reporteddate", "reportedat", "submitdate", "submittedat", "submitted", "loggeddate", "logged", "datelogged", "raised", "raisedon", "raiseddate", "datecreated", "dateopened"],
        [TicketField.Priority] = ["priority", "prio", "incidentpriority", "ticketpriority", "severity", "priorityname"],
        [TicketField.Status] = ["state", "status", "incidentstate", "ticketstatus", "incidentstatus"],
        [TicketField.Category] = ["category", "requesttype", "issuetype", "type", "categorization", "operationalcategorization", "incidentcategory", "ticketcategory", "tickettype"],
        [TicketField.AssignmentGroup] = ["assignmentgroup", "assignedgroup", "team", "supportgroup", "resolvergroup", "queue", "group", "assignedteam", "resolverteam", "ownergroup"],
        [TicketField.Service] = ["businessservice", "service", "configurationitem", "ci", "cmdbci", "application", "affectedservice", "product", "component", "components", "system"],
        [TicketField.Channel] = ["contacttype", "channel", "source", "reportedsource", "reportedvia", "via", "origin", "contactchannel", "createdvia"],
        [TicketField.Responded] = ["firstresponse", "firstresponseat", "firstresponsedate", "firstresponsetime", "respondedat", "responded", "responsedate", "acknowledged", "acknowledgedat", "acknowledgeddate", "ackat", "firstreplyat", "firstreply", "firstrespondedat", "ufirstresponse"],
        [TicketField.Resolved] = ["resolvedat", "resolved", "resolveddate", "resolutiondate", "resolvedon", "solvedat", "solved", "fixeddate", "dateresolved", "resolutiontime"],
        [TicketField.Closed] = ["closedat", "closed", "closeddate", "closedon", "closetime", "dateclosed", "closedtime"],
        [TicketField.ReopenCount] = ["reopencount", "reopened", "timesreopened", "reopens", "numberofreopens", "reopencounter", "reopenedcount"],
        [TicketField.ReassignmentCount] = ["reassignmentcount", "reassignments", "groupreassignments", "timesreassigned", "hops", "grouphops", "reassigned", "transfercount"],
        [TicketField.SlaMet] = ["madesla", "slamet", "withinsla", "slaachieved", "slaresult", "metsla", "slacompliant", "slabreached", "breachedsla", "slabreach", "breached", "resolutionslabreached"],
    };

    public static string Normalize(string header)
    {
        var sb = new StringBuilder(header.Length);
        foreach (var ch in header)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    public static AutoMapResult Map(RawTable table)
    {
        var normalized = table.Headers.Select(Normalize).ToArray();
        var candidates = new List<(TicketField field, int column, double score)>();

        foreach (var (field, names) in Synonyms)
        {
            var kind = TicketFields.Info(field).Kind;
            for (var c = 0; c < normalized.Length; c++)
            {
                var h = normalized[c];
                if (h.Length == 0) continue;
                double score = 0;
                for (var i = 0; i < names.Length; i++)
                {
                    var name = names[i];
                    // Earlier synonyms are more specific, so they rank slightly higher.
                    var rankBonus = 0.05 * (1 - (double)i / names.Length);
                    if (h == name) score = Math.Max(score, 0.9 + rankBonus);
                    else if (name.Length >= 4 && h.Contains(name, StringComparison.Ordinal)) score = Math.Max(score, 0.6 + rankBonus);
                    else if (h.Length >= 4 && name.Contains(h, StringComparison.Ordinal)) score = Math.Max(score, 0.45 + rankBonus);
                }
                if (score <= 0) continue;

                if (kind == FieldKind.Date)
                {
                    var share = DateShare(table, c);
                    if (share < 0.6) continue; // A "Resolved" column of yes/no isn't a date.
                    score += 0.05 * share;
                }
                candidates.Add((field, c, score));
            }
        }

        // Greedy: best scores first, one column per field and one field per column.
        var mapping = new ColumnMapping();
        var usedColumns = new HashSet<int>();
        var suggestions = new Dictionary<TicketField, FieldSuggestion>();
        foreach (var (field, column, score) in candidates.OrderByDescending(x => x.score))
        {
            if (suggestions.ContainsKey(field) || usedColumns.Contains(column)) continue;
            usedColumns.Add(column);
            mapping[field] = table.Headers[column];
            suggestions[field] = new FieldSuggestion(field, table.Headers[column], Math.Min(1, score));
        }

        if (mapping[TicketField.SlaMet] is { } slaColumn)
            mapping.SlaColumnIsBreachFlag = Normalize(slaColumn).Contains("breach", StringComparison.Ordinal);

        var dateValues = new[] { TicketField.Opened, TicketField.Responded, TicketField.Resolved, TicketField.Closed }
            .Select(f => mapping[f])
            .Where(c => c is not null)
            .SelectMany(c => table.Sample(IndexOf(table, c!), 500));
        var order = DateParser.DetectOrder(dateValues);
        mapping.DateOrder = DateOrder.Auto;

        var all = TicketFields.All
            .Select(f => suggestions.TryGetValue(f.Field, out var s) ? s : new FieldSuggestion(f.Field, null, 0))
            .ToList();
        return new AutoMapResult(mapping, all, order);
    }

    public static int IndexOf(RawTable table, string column)
    {
        for (var i = 0; i < table.Headers.Count; i++)
            if (string.Equals(table.Headers[i], column, StringComparison.Ordinal)) return i;
        for (var i = 0; i < table.Headers.Count; i++)
            if (string.Equals(table.Headers[i], column, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static double DateShare(RawTable table, int column)
    {
        var total = 0;
        var ok = 0;
        foreach (var v in table.Sample(column, 100))
        {
            total++;
            if (DateParser.TryParse(v, DateOrder.Auto, out _)) ok++;
        }
        return total == 0 ? 0.6 : (double)ok / total; // An empty column may still be the right one.
    }
}
