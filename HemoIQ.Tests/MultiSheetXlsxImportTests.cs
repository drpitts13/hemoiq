using System.IO.Compression;
using System.Text;
using HemoIQ.Services;
using HemoIQ.Services.Vendors;

namespace HemoIQ.Tests;

/// <summary>
/// Workbooks with a cover or instruction sheet before the antigram, or one lot per sheet.
/// Only the first sheet used to be read, so such files failed or imported the wrong lot.
/// </summary>
public class MultiSheetXlsxImportTests
{
    private const string Ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static string Row(int r, params string[] values) =>
        $"<row r=\"{r}\">" + string.Concat(values.Select((v, i) =>
            $"<c r=\"{(char)('A' + i)}{r}\" t=\"inlineStr\"><is><t>{v}</t></is></c>")) + "</row>";

    private static string Antigram(string dForCell1) =>
        Row(1, "Cell", "D", "C", "E", "c", "e", "K", "k") +
        Row(2, "1", dForCell1, "+", "0", "0", "+", "0", "+") +
        Row(3, "2", "0", "0", "0", "+", "+", "+", "+");

    /// <summary>Workbook with sheets in tab order; the archive order is deliberately reversed.</summary>
    private static byte[] Workbook(params (string Name, string SheetData)[] sheets)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, string text)
            {
                using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
            var sheetEls = string.Concat(sheets.Select((s, i) => $"<sheet name=\"{s.Name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>"));
            Add("xl/workbook.xml", $"<workbook xmlns=\"{Ns}\" xmlns:r=\"{RelNs}\"><sheets>{sheetEls}</sheets></workbook>");
            var rels = string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Target=\"worksheets/s{i + 1}.xml\"/>"));
            Add("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">{rels}</Relationships>");
            for (var i = sheets.Length - 1; i >= 0; i--)
                Add($"xl/worksheets/s{i + 1}.xml", $"<worksheet xmlns=\"{Ns}\"><sheetData>{sheets[i].SheetData}</sheetData></worksheet>");
        }
        return ms.ToArray();
    }

    [Fact]
    public void ReadSheets_ReturnsEverySheet_InTabOrder_WithNames()
    {
        var bytes = Workbook(("Instructions", Row(1, "Read me")), ("Lot A", Antigram("+")));
        var sheets = XlsxGridReader.ReadSheets(bytes);
        Assert.Equal(new[] { "Instructions", "Lot A" }, sheets.Select(s => s.Name));
        Assert.Equal("Read me", sheets[0].Rows[0][0]);
        Assert.Equal("Cell", sheets[1].Rows[0][0]);
    }

    [Fact]
    public void CoverSheetBeforeTheAntigram_IsSkipped()
    {
        var bytes = Workbook(("Cover", Row(1, "Panel insert", "see next tab")), ("Antigram", Antigram("+")));
        var result = VendorAntigramParser.ParseXlsx(bytes, "Lab", "panel.xlsx", null);
        Assert.True(result.Success, string.Join("; ", result.Errors));
        Assert.Equal(2, result.Cells.Count);
        Assert.Equal("+", result.Cells[0].GetAntigen("D"));
        Assert.Null(result.SpecialNotes); // only one antigram sheet: nothing to note
    }

    [Fact]
    public void SeveralAntigramSheets_FirstIsImportedByDefault_AndTheNoteSaysSo()
    {
        var bytes = Workbook(("Lot A", Antigram("+")), ("Lot B", Antigram("0")));
        Assert.Equal(new[] { "Lot A", "Lot B" }, VendorAntigramParser.XlsxAntigramSheets(bytes));

        var result = VendorAntigramParser.ParseXlsx(bytes, "Lab", "lots.xlsx", null);
        Assert.Equal("+", result.Cells[0].GetAntigen("D"));
        Assert.Contains("worksheet 'Lot A' (2 antigram sheets", result.SpecialNotes);
    }

    [Fact]
    public void NamedSheet_IsImported_AndAnUnknownNameIsRefused()
    {
        var bytes = Workbook(("Lot A", Antigram("+")), ("Lot B", Antigram("0")));
        var b = VendorAntigramParser.ParseXlsx(bytes, "Lab", "lots.xlsx", null, sheetName: "Lot B");
        Assert.True(b.Success);
        Assert.Equal("-", b.Cells[0].GetAntigen("D"));
        Assert.Contains("worksheet 'Lot B'", b.SpecialNotes);

        var missing = VendorAntigramParser.ParseXlsx(bytes, "Lab", "lots.xlsx", null, sheetName: "lot b");
        Assert.False(missing.Success);
        Assert.Contains("no worksheet named 'lot b'", missing.Errors.Single());
    }

    [Fact]
    public void LabImport_ThreadsTheChosenSheet()
    {
        var bytes = Workbook(("Lot A", Antigram("+")), ("Lot B", Antigram("0")));
        var lab = PanelCsvService.ImportBytes(bytes, "lots.xlsx", "Lot B");
        Assert.True(lab.Success, string.Join("; ", lab.Errors));
        Assert.Equal("-", lab.Cells.First(c => c.CellNumber == "1").Antigens["D"]);
    }

    [Fact]
    public void NoSheetReadsAsAnAntigram_ErrorNamesTheSheetsTried()
    {
        var bytes = Workbook(("Cover", Row(1, "nothing")), ("Notes", Row(1, "still nothing")));
        var result = VendorAntigramParser.ParseXlsx(bytes, "Lab", "bad.xlsx", null);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("tried 'Cover', 'Notes'"));
    }
}
