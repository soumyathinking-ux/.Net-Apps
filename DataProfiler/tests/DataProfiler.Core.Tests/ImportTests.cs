using System.Text;
using DataProfiler.Core.Import;

namespace DataProfiler.Core.Tests;

public class ImportTests
{
    private static Stream Text(string s, Encoding? e = null) => new MemoryStream((e ?? new UTF8Encoding(false)).GetBytes(s));

    [Theory]
    [InlineData("a,b,c\n1,2,3\n4,5,6\n", ",")]
    [InlineData("a;b;c\n1;2;3\n4;5;6\n", ";")]
    [InlineData("a\tb\tc\n1\t2\t3\n", "\t")]
    [InlineData("a|b|c\n1|2|3\n", "|")]
    public void Detects_the_delimiter(string text, string expected) =>
        Assert.Equal(expected, CsvFileReader.DetectDelimiter(text));

    [Fact]
    public void Semicolon_files_with_decimal_commas_keep_semicolon() =>
        Assert.Equal(";", CsvFileReader.DetectDelimiter("name;amount\nA;1,5\nB;2,75\nC;3,0\n"));

    [Fact]
    public void Skips_title_lines_above_the_header()
    {
        var csv = "Monthly sales extract\nGenerated for review\n\nOrder,Date,Amount\nA1,2026-01-03,100\nA2,2026-01-04,200\nA3,2026-01-05,300\n";
        var t = CsvFileReader.Read(Text(csv), "t.csv");
        Assert.Equal(["Order", "Date", "Amount"], t.Headers);
        Assert.Equal(3, t.Rows.Count);
        Assert.Contains(t.LoadNotes, n => n.Contains("above the header"));
    }

    [Fact]
    public void Reads_windows_1252_text()
    {
        var csv = "Name;City\nJosé;São Paulo\nRenée;Montréal\n";
        var t = CsvFileReader.Read(Text(csv, TextEncodingDetector.Windows1252), "t.csv");
        Assert.Equal("José", t.Rows[0][0]);
        Assert.Contains(t.LoadNotes, n => n.Contains("1252"));
    }

    [Fact]
    public void Utf8_with_bom_is_detected()
    {
        var (_, name) = TextEncodingDetector.Detect(new UTF8Encoding(true).GetPreamble().Concat("a,b"u8.ToArray()).ToArray(), true);
        Assert.Contains("UTF-8", name);
    }

    [Fact]
    public void Blank_and_duplicate_headers_get_unique_names()
    {
        var headers = HeaderDetector.MakeUnique(HeaderDetector.MakeHeaders(["Name", "", "Name", null], 4));
        Assert.Equal(4, headers.Distinct().Count());
        Assert.Contains("Column 2", headers);
    }

    [Fact]
    public void Samples_large_csv_files_down_to_the_row_limit()
    {
        var sb = new StringBuilder("id,value\n");
        for (var i = 0; i < 5000; i++) sb.Append(i).Append(',').Append(i % 97).Append('\n');
        var t = CsvFileReader.Read(Text(sb.ToString()), "big.csv", new LoadOptions { MaxRows = 1000 });
        Assert.Equal(1000, t.Rows.Count);
        Assert.Equal(5000, t.TotalRowCount);
        Assert.True(t.IsSampled);
    }

    [Fact]
    public void Json_flattens_nested_objects_found_under_a_wrapper()
    {
        var json = """{"meta":{"v":1},"data":{"people":[{"name":"A","address":{"city":"Pune"},"tags":["x","y"]},{"name":"B","address":{"city":"Delhi"},"tags":[]}]}}""";
        var t = JsonFileReader.Read(Text(json), "p.json");
        Assert.Contains("address.city", t.Headers);
        Assert.Equal(2, t.Rows.Count);
        var tags = t.Rows[0][t.Headers.ToList().IndexOf("tags")];
        Assert.Equal("x; y", tags);
    }

    [Fact]
    public void Json_lines_are_supported()
    {
        var t = JsonFileReader.Read(Text("{\"a\":1}\n{\"a\":2}\n{\"a\":3}\n"), "p.ndjson");
        Assert.Equal(3, t.Rows.Count);
    }

    [Fact]
    public void Xml_finds_the_repeating_record_and_reads_attributes()
    {
        var xml = "<root><info>x</info><items><item sku=\"A1\"><qty>3</qty></item><item sku=\"A2\"><qty>5</qty></item><item sku=\"A3\"><qty>1</qty></item></items></root>";
        var t = XmlFileReader.Read(Text(xml), "i.xml");
        Assert.Equal(3, t.Rows.Count);
        Assert.Contains("sku", t.Headers);
        Assert.Contains("qty", t.Headers);
    }

    [Fact]
    public void Xml_with_a_dtd_is_refused_safely()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE r [<!ENTITY e \"x\">]><r><i>&e;</i><i>2</i></r>";
        Assert.ThrowsAny<Exception>(() => XmlFileReader.Read(Text(xml), "bad.xml"));
    }

    [Fact]
    public void Unknown_extensions_are_not_supported()
    {
        Assert.False(FileLoader.IsSupported("notes.pdf"));
        Assert.True(FileLoader.IsSupported("data.CSV"));
        Assert.True(FileLoader.IsSupported("data.parquet"));
    }
}
