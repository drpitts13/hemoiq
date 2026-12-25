using System.IO.Compression;
using System.Xml.Linq;
using HemoIQ.Services;

namespace HemoIQ.Tests;

/// <summary>The minimal SpreadsheetML writer (#47): HemoIQ's own reader reads it back, and the package has the required parts.</summary>
public class XlsxWriterTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static byte[] Sample() => XlsxWriter.ToBytes(new[]
    {
        new XlsxWorksheet("Counts", new List<IReadOnlyList<object?>>
        {
            new object?[] { "Month", "anti-E", "anti-e" },
            new object?[] { "2026-01", 3, 1 },
            new object?[] { "2026-02", 0, 2.5 },
            new object?[] { "  spaced  ", null, "<&>\"" },
        }),
        new XlsxWorksheet("Patients", new List<IReadOnlyList<object?>>
        {
            new object?[] { "MRN", "Antibody" },
            new object?[] { "000123", "anti-K" },
        }, BoldHeader: false),
    });

    [Fact]
    public void Package_HasTheRequiredParts_AndOneWorksheetPartPerSheet()
    {
        using var zip = new ZipArchive(new MemoryStream(Sample()), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);
        foreach (var part in XlsxWriter.RequiredParts)
            Assert.Contains(part, names);
        Assert.Contains("xl/worksheets/sheet1.xml", names);
        Assert.Contains("xl/worksheets/sheet2.xml", names);

        var types = XDocument.Load(zip.GetEntry("[Content_Types].xml")!.Open());
        var overrides = types.Descendants().Where(e => e.Name.LocalName == "Override")
            .Select(e => (string)e.Attribute("PartName")!).ToList();
        Assert.Contains("/xl/workbook.xml", overrides);
        Assert.Contains("/xl/styles.xml", overrides);
        Assert.Contains("/xl/worksheets/sheet2.xml", overrides);

        var rels = XDocument.Load(zip.GetEntry("_rels/.rels")!.Open());
        Assert.Contains(rels.Descendants(), e => (string?)e.Attribute("Target") == "xl/workbook.xml");
    }

    [Fact]
    public void XlsxGridReader_ReadsEverySheet_WithTextAndNumbers()
    {
        var sheets = XlsxGridReader.ReadSheets(Sample());
        Assert.Equal(new[] { "Counts", "Patients" }, sheets.Select(s => s.Name));
        var counts = sheets[0].Rows;
        Assert.Equal(new[] { "Month", "anti-E", "anti-e" }, counts[0]);
        Assert.Equal(new[] { "2026-01", "3", "1" }, counts[1]);
        Assert.Equal("2.5", counts[2][2]);
        Assert.Equal("  spaced  ", counts[3][0]);
        Assert.Equal("", counts[3][1]);
        Assert.Equal("<&>\"", counts[3][2]);
        Assert.Equal(new[] { "000123", "anti-K" }, sheets[1].Rows[1]);
    }

    [Fact]
    public void Numbers_AreNumericCells_AndTheHeaderRowIsBoldWhenAsked()
    {
        using var zip = new ZipArchive(new MemoryStream(Sample()), ZipArchiveMode.Read);
        var sheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var cells = sheet.Descendants(Main + "c").ToList();
        var b2 = cells.Single(c => (string?)c.Attribute("r") == "B2");
        Assert.Null(b2.Attribute("t")); // a number, not text
        Assert.Equal("3", b2.Element(Main + "v")!.Value);
        Assert.All(cells.Where(c => ((string)c.Attribute("r")!).EndsWith("1", StringComparison.Ordinal) && ((string)c.Attribute("r")!).Length == 2),
            c => Assert.Equal("1", (string?)c.Attribute("s")));
        Assert.DoesNotContain(cells, c => (string?)c.Attribute("r") == "B4"); // null is left empty

        var plain = XDocument.Load(zip.GetEntry("xl/worksheets/sheet2.xml")!.Open());
        Assert.All(plain.Descendants(Main + "c"), c => Assert.Null(c.Attribute("s")));

        var styles = XDocument.Load(zip.GetEntry("xl/styles.xml")!.Open());
        Assert.Single(styles.Descendants(Main + "b"));
    }

    [Fact]
    public void Numbers_UseTheInvariantCulture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var bytes = XlsxWriter.ToBytes(new[] { new XlsxWorksheet("S", new List<IReadOnlyList<object?>> { new object?[] { 12.75 } }, false) });
            Assert.Equal("12.75", XlsxGridReader.ReadFirstSheet(bytes)[0][0]);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void ColumnName_MatchesTheReader(int index, string name)
    {
        Assert.Equal(name, XlsxWriter.ColumnName(index));
        Assert.Equal(index, XlsxGridReader.ColumnIndex(name + "1"));
    }

    [Fact]
    public void SheetNames_AreCleanedAndMadeUnique()
    {
        var names = XlsxWriter.UniqueSheetNames(new[] { "a/b", "A/B", "", new string('x', 40), "Sheet" });
        Assert.Equal("ab", names[0]);
        Assert.Equal("AB (2)", names[1]);
        Assert.Equal("Sheet3", names[2]);
        Assert.Equal(31, names[3].Length);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Write_RefusesAnEmptyWorkbook() =>
        Assert.Throws<ArgumentException>(() => XlsxWriter.ToBytes(Array.Empty<XlsxWorksheet>()));
}
