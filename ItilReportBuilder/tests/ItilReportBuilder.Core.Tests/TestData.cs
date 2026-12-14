using System.Text;
using ItilReportBuilder.Core.Import;
using ItilReportBuilder.Core.Kpi;
using ItilReportBuilder.Core.Mapping;
using ItilReportBuilder.Core.Parsing;

namespace ItilReportBuilder.Core.Tests;

internal static class TestData
{
    public static RawTable Csv(string text, string name = "test.csv") =>
        CsvTableReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), name);

    public static ImportResult Import(string csv, out ColumnMapping mapping)
    {
        var table = Csv(csv);
        mapping = ColumnAutoMapper.Map(table).Mapping;
        return TicketNormalizer.Normalize(table, mapping);
    }

    /// <summary>
    /// Six fictional tickets small enough to check every KPI by hand. The working week is
    /// Mon 2 to Fri 6 March 2026; business hours are the defaults (09:00-17:00, Mon-Fri).
    /// </summary>
    public const string HandChecked =
        """
        Number,Opened,Priority,State,Category,Assignment group,Resolved,Reopen count,Reassignment count
        INC1,2026-03-02 10:00,P1,Resolved,Network,Network Ops,2026-03-02 12:00,0,0
        INC2,2026-03-02 10:00,P1,Resolved,Network,Network Ops,2026-03-02 16:00,1,1
        INC3,2026-03-02 16:00,P3,Resolved,Software,Service Desk,2026-03-04 10:00,0,0
        INC4,2026-03-03 09:00,P3,Open,Software,Service Desk,,,
        INC5,2026-03-04 09:00,P2,Cancelled,Hardware,Service Desk,,,
        INC6,2026-02-27 09:00,P4,Resolved,Hardware,Service Desk,2026-03-03 09:00,0,2
        """;

    public static ReportSettings MarchWeek() => new()
    {
        From = new DateOnly(2026, 3, 2),
        To = new DateOnly(2026, 3, 6),
    };

    public static string TempFile(string extension) =>
        Path.Combine(Path.GetTempPath(), "irb-tests-" + Guid.NewGuid().ToString("N") + extension);
}
