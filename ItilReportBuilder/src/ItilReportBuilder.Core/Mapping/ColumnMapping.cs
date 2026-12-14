using ItilReportBuilder.Core.Models;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Mapping;

/// <summary>Which source column feeds each field, plus how to read dates.</summary>
public sealed class ColumnMapping
{
    private readonly Dictionary<TicketField, string> _columns = new();

    public DateOrder DateOrder { get; set; } = DateOrder.Auto;

    /// <summary>True when the SLA column says "breached" rather than "met", so its values are flipped.</summary>
    public bool SlaColumnIsBreachFlag { get; set; }

    public IReadOnlyDictionary<TicketField, string> Columns => _columns;

    public string? this[TicketField field]
    {
        get => _columns.TryGetValue(field, out var c) ? c : null;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) _columns.Remove(field);
            else _columns[field] = value;
        }
    }

    public bool IsMapped(TicketField field) => _columns.ContainsKey(field);

    public IReadOnlyList<TicketField> MissingRequired() =>
        TicketFields.All.Where(f => f.Required && !IsMapped(f.Field)).Select(f => f.Field).ToList();

    public ColumnMapping Clone()
    {
        var copy = new ColumnMapping { DateOrder = DateOrder, SlaColumnIsBreachFlag = SlaColumnIsBreachFlag };
        foreach (var (k, v) in _columns) copy._columns[k] = v;
        return copy;
    }
}
