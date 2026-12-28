using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Barcodes;
using HemoIQ.Services.Vendors;
using HemoIQ.Tests.Infrastructure;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace HemoIQ.Tests;

/// <summary>
/// Vendor PDF antigram import (#29) with generated PDFs (no vendor files), and ISBT 128 lot and
/// expiry barcodes (#28).
/// </summary>
public sealed class PdfAntigramImportTests : IDisposable
{
    private readonly string _pdf = Path.Combine(Path.GetTempPath(), $"antigram_{Guid.NewGuid():N}.pdf");

    public void Dispose()
    {
        try { File.Delete(_pdf); } catch (IOException) { }
    }

    private static readonly string[] Header = { "D", "C", "E", "c", "e", "K", "k", "Fya", "Fyb", "Jka", "Jkb", "S", "s" };

    /// <summary>
    /// A two-page antigram: header and cells 1-6 on page 1, cells 7-10 on page 2 without a header,
    /// a footnote row that starts with a digit, a "w" weak value, an NT and a blank.
    /// </summary>
    private void WriteTwoPageAntigram()
    {
        using var doc = new PdfDocument();
        var font = new XFont("Arial", 9);
        void Row(XGraphics g, double y, string cell, string[] values)
        {
            g.DrawString(cell, font, XBrushes.Black, 20, y);
            for (var i = 0; i < values.Length; i++)
                if (values[i].Length > 0) g.DrawString(values[i], font, XBrushes.Black, 70 + i * 36, y);
        }
        string[] Values(int n) => Header.Select((_, i) => (n + i) % 3 == 0 ? "0" : "+").ToArray();

        var p1 = doc.AddPage();
        p1.Width = XUnit.FromPoint(620);
        p1.Height = XUnit.FromPoint(420);
        using (var g = XGraphics.FromPdfPage(p1))
        {
            g.DrawString("Reagent red blood cells LOT 45161.77.1 Exp. date: 2027.02.15", font, XBrushes.Black, 20, 30);
            for (var i = 0; i < Header.Length; i++) g.DrawString(Header[i], font, XBrushes.Black, 70 + i * 36, 70);
            for (var n = 1; n <= 6; n++)
            {
                var v = Values(n);
                if (n == 2) v[7] = "w";   // weak Fya
                if (n == 3) v[9] = "NT";  // Jka not tested
                if (n == 4) v[12] = "";   // s blank on the sheet
                Row(g, 70 + n * 24, n.ToString(System.Globalization.CultureInfo.InvariantCulture), v);
            }
        }
        var p2 = doc.AddPage();
        p2.Width = XUnit.FromPoint(620);
        p2.Height = XUnit.FromPoint(420);
        using (var g = XGraphics.FromPdfPage(p2))
        {
            for (var n = 7; n <= 10; n++)
                Row(g, 40 + (n - 6) * 24, n.ToString(System.Globalization.CultureInfo.InvariantCulture), Values(n));
            g.DrawString("1 Weak reactions with some anti-Fya reagents.", font, XBrushes.Black, 20, 200);
        }
        doc.Save(_pdf);
    }

    [Fact]
    public void Pdf_ReadsCellsAcrossPages_AndReportsWhatItCouldNotRead()
    {
        WriteTwoPageAntigram();
        var parsed = VendorAntigramParser.ParsePdf(File.ReadAllBytes(_pdf), "Lab", "antigram.pdf", null);
        Assert.True(parsed.Success, string.Join("\n", parsed.Errors));
        Assert.Equal(Enumerable.Range(1, 10).Select(n => n.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            parsed.Cells.Select(c => c.CellNumber));
        Assert.Equal(Header, parsed.AntigenOrder.Take(Header.Length));
        Assert.Equal("+", parsed.Cells[1].GetAntigen("Fya"));          // w = weak positive
        Assert.Equal(AntigenConstants.AntigenNotTested, parsed.Cells[2].PrintedAntigen("Jka"));
        Assert.Equal(AntigenConstants.AntigenNotTested, parsed.Cells[3].PrintedAntigen("s"));  // blank is NT, never negative
        Assert.False(parsed.Cells[3].HasTypedAntigen("s"));
        // c and C, k and K stay distinct columns.
        // Column i of cell n is "0" when (n + i) % 3 == 0: cell 2 has C (i=1) 0 and c (i=3) +;
        // cell 1 has K (i=5) 0 and k (i=6) +.
        Assert.Equal("-", parsed.Cells[1].GetAntigen("C"));
        Assert.Equal("+", parsed.Cells[1].GetAntigen("c"));
        Assert.Equal("-", parsed.Cells[0].GetAntigen("K"));
        Assert.Equal("+", parsed.Cells[0].GetAntigen("k"));
        Assert.Equal("45161.77.1", parsed.LotNumber);
        Assert.Contains(parsed.Warnings, w => w.Contains("blank", StringComparison.Ordinal) && w.Contains("cell 4 s", StringComparison.Ordinal));
        Assert.Contains(parsed.Warnings, w => w.Contains("page(s) 2", StringComparison.Ordinal));
        Assert.Contains(parsed.Warnings, w => w.Contains("skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void Pdf_GoesThroughTheLabImportAndItsReview()
    {
        WriteTwoPageAntigram();
        var imported = PanelCsvService.Import(_pdf);
        Assert.True(imported.Success, string.Join("\n", imported.Errors));
        Assert.Equal("45161.77.1", imported.LotNumber);
        Assert.Equal("2027-02-15", imported.ExpirationDate);
        Assert.Equal(10, imported.Cells.Count);
        Assert.NotEmpty(imported.Warnings);

        using var iso = new IsolatedDatabase();
        var outcome = new LabPanelImportService(iso.Db).Import(imported, new LabPanelImportRequest
        {
            Name = "PDF lot", LotNumber = imported.LotNumber, Vendor = "Lab", ExpirationDate = imported.ExpirationDate,
            NumCells = 10, StartCell = 1,
        });
        var panel = iso.Db.GetPanel(outcome.PanelId)!;
        Assert.False(panel.IsActive);                     // stored inactive for review, like an XLSX import
        Assert.Equal("pdf", panel.SourceFormat);
        Assert.Contains("blank on the sheet", outcome.Review.Explanation);
        Assert.Equal(AntigenConstants.AntigenNotTested, iso.Db.GetPanelCells(outcome.PanelId).Single(c => c.CellNumber == "4").PrintedAntigen("s"));
    }

    [Fact]
    public void Pdf_WithoutAnAntigenTable_SaysSo()
    {
        using (var doc = new PdfDocument())
        {
            var page = doc.AddPage();
            using var g = XGraphics.FromPdfPage(page);
            g.DrawString("Package insert. No table here.", new XFont("Arial", 10), XBrushes.Black, 20, 40);
            doc.Save(_pdf);
        }
        var parsed = VendorAntigramParser.ParsePdf(File.ReadAllBytes(_pdf), "Lab", "insert.pdf", null);
        Assert.False(parsed.Success);
        Assert.Contains(parsed.Errors, e => e.Contains("antigen header", StringComparison.Ordinal));
    }

    // ── ISBT 128 (#28) ──

    [Fact]
    public void Isbt128_LotAndExpiry()
    {
        var expiry = Gs1Parser.Parse("=>027046");                // day 46 of 2027
        Assert.True(expiry.IsIsbt128);
        Assert.Equal("2027-02-15", expiry.ExpirationDate);

        var lot = Gs1Parser.Parse("&-0045161771");
        Assert.Equal("45161771", lot.LotNumber);
        Assert.Contains(lot.Notes, n => n.Contains("zero-padded", StringComparison.Ordinal));

        var compound = Gs1Parser.Parse("]C0=-W1A1234567&-00LOT98765&>0270461200");
        Assert.True(compound.IsIsbt128);
        Assert.Equal("LOT98765", compound.LotNumber);
        Assert.Equal("2027-02-15", compound.ExpirationDate);
        Assert.Equal("W1", compound.Manufacturer);
        Assert.Equal("A1234567", compound.CatalogNumber);
        Assert.Contains("ISBT 128", compound.Describe());

        Assert.Equal("2028-12-31", Isbt128Parser.ParseCyyjjj("028366")); // leap year
        Assert.Null(Isbt128Parser.ParseCyyjjj("027366"));
        Assert.Null(Isbt128Parser.ParseCyyjjj("027000"));
    }

    [Fact]
    public void Isbt128_ContainerLot_AndAntigenStructuresAreNotRead()
    {
        Assert.Equal("1234rZ", Gs1Parser.Parse("&)00001234rZ").LotNumber);
        var antigens = Gs1Parser.Parse("=\\620000000000000000");
        Assert.True(antigens.IsIsbt128);
        Assert.Null(antigens.LotNumber);
        Assert.Contains(antigens.Notes, n => n.Contains("not read as antigram typing", StringComparison.Ordinal));
        Assert.Contains(Gs1Parser.Parse("=>02704").Notes, n => n.Contains("shorter", StringComparison.Ordinal));
    }

    [Fact]
    public void Isbt128_DoesNotChangeGs1OrPlainText()
    {
        Assert.True(Gs1Parser.Parse("(01)09506000134352(17)270215(10)ABC").IsGs1);
        Assert.False(Gs1Parser.Parse("LOT 12345 EXP 2027-02-15").IsIsbt128);
        Assert.Equal("2027-02-15", Gs1Parser.Parse("LOT 12345 EXP 2027-02-15").ExpirationDate);
    }

    [Fact]
    public void Isbt128_LotIsComparedWithTheSheet()
    {
        var read = new BarcodeReadResult();
        read.Barcodes.Add(new DecodedBarcode("CODE_128", "&-0045161771", 1, Gs1Parser.Parse("&-0045161771")));
        read.Barcodes.Add(new DecodedBarcode("CODE_128", "=>027046", 1, Gs1Parser.Parse("=>027046")));
        var findings = PanelBarcodeCheck.Compare(read, "45161771", null);
        Assert.False(findings.HasMismatch);
        Assert.Equal("2027-02-15", findings.PrefillExpiry);
    }
}
