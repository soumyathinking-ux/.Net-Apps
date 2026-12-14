using ItilReportBuilder.Core.Kpi;

namespace ItilReportBuilder.Core.Export;

/// <summary>Wording shared by every export format.</summary>
public static class ReportText
{
    public static string RagLabel(Rag rag) => rag switch
    {
        Rag.Green => "On target",
        Rag.Amber => "Watch",
        Rag.Red => "Off target",
        _ => "",
    };

    public static string RagColor(Rag rag) => rag switch
    {
        Rag.Green => "#0aac23",
        Rag.Amber => "#fbb315",
        Rag.Red => "#dc3c3d",
        _ => "#9c9c9c",
    };

    public static string RagIcon(Rag rag) => rag switch
    {
        Rag.Green => "✔",   // check mark
        Rag.Amber => "▲",   // triangle
        Rag.Red => "✖",     // cross
        _ => "",
    };

    public static string SlaClockText(ReportSettings s) =>
        $"Business hours {s.BusinessHours.Start:HH\\:mm} to {s.BusinessHours.End:HH\\:mm}, " +
        string.Join(", ", s.BusinessHours.WorkingDays.OrderBy(d => ((int)d + 6) % 7).Select(d => d.ToString()[..3])) +
        (s.BusinessHours.Holidays.Count > 0 ? $", {s.BusinessHours.Holidays.Count} holiday(s) excluded" : "");

    public static string SlaSourceText(ReportSettings s) => s.SlaSource == SlaSource.FromFile
        ? "SLA met/breached taken from the file's SLA column where a row has one; worked out from the targets otherwise."
        : "SLA met/breached worked out from the timestamps and the targets below.";

    public const string Method =
        "Periods run from midnight on the first day to midnight after the last day. Times are read as written in the file " +
        "(no time-zone conversion). Resolution time uses the resolved time, or the closed time when there is no resolved time. " +
        "Cancelled incidents count as opened but are left out of resolution, SLA and backlog figures. Medians and P90 use the " +
        "same interpolation as Excel's PERCENTILE.INC.";
}
