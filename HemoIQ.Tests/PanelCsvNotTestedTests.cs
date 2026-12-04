using System.Text;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Vendors;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// CSV export wrote an untested antigen as "-", so a lot moved through Export and Import came back typed negative
/// where it was never tested, and Import refused NT outright. Export now writes NT, and NT (or "/", the not-tested
/// mark on vendor sheets) imports as not tested, never as negative. A scanned-image PDF says plainly why it cannot
/// be read.
/// </summary>
public class PanelCsvNotTestedTests
{
    [Theory]
    [InlineData("NT")]
    [InlineData("nt")]
    [InlineData("N/T")]
    [InlineData("/")]
    [InlineData("ND")]
    [InlineData("?")]
    public void NotTestedMarks_ImportAsNotTested(string raw)
    {
        Assert.Equal(AntigenConstants.AntigenNotTested, PanelCsvService.NormalizeAntigen(raw));
    }

    [Fact]
    public void AnExportedPanelWithAnUntestedAntigen_ImportsBack()
    {
        using var iso = new IsolatedDatabase();
        var panel = iso.Db.AddPanel("RT", "L-RT", "V", 2, null, false, startTypedNegative: true);
        var cell1 = iso.Db.GetPanelCells(panel).Single(c => c.CellNumber == "1");
        iso.Db.UpdatePanelCellAntigen(cell1.Id, "Jsa", AntigenConstants.AntigenNotTested);
        iso.Db.UpdatePanelCellAntigen(cell1.Id, "K", "+");
        var path = Path.Combine(Path.GetTempPath(), "hemoiq-nt-" + Guid.NewGuid() + ".csv");
        try
        {
            PanelCsvService.Export(iso.Db.GetPanelCells(panel), path);
            var parsed = PanelCsvService.Import(path);
            Assert.Empty(parsed.Errors);
            var back = parsed.Cells.Single(c => c.CellNumber == "1");
            Assert.Equal(AntigenConstants.AntigenNotTested, back.Antigens["Jsa"]);
            Assert.Equal("+", back.Antigens["K"]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AnInvalidValue_NamesNTAsAllowed()
    {
        var parsed = PanelCsvService.ImportBytes(Encoding.UTF8.GetBytes("Cell,D\n1,x\n"), "bad.csv");
        Assert.Contains(parsed.Errors, e => e.Contains("(use +, − or NT)"));
    }

    // Ortho Resolve Panel A lot VRA524, transcribed from a scanned antigram sheet ("/" printed as NT).
    private const string OrthoCsv = @"Cell,Donor,Rh,D,C,E,c,e,f,Cw,V,K,k,Kpa,Kpb,Jsa,Jsb,Fya,Fyb,Jka,Jkb,Xga,Lea,Leb,S,s,M,N,P1,Lua,Lub,Special types
1,334637,R1wR1,+,+,-,-,+,-,+,-,-,+,-,+,NT,+,-,+,+,+,+,-,+,+,+,+,-,-,-,+,
2,331337,R1R1,+,+,-,-,+,-,-,-,-,+,-,+,NT,+,+,-,-,+,+,-,+,-,+,+,-,+,-,+,P1 +s (strong) on vendor sheet
3,336726,R2R2,+,-,+,+,-,-,-,NT,-,+,-,+,NT,+,-,+,+,+,+,+,-,-,+,-,+,+,-,+,HLA+
4,336967,Ror,+,-,-,+,+,+,-,NT,-,+,-,+,NT,+,+,-,+,+,+,-,-,+,+,+,+,+,-,+,
5,308094,r'r,-,+,-,+,+,+,-,-,-,+,-,+,-,+,+,-,+,-,+,-,+,+,-,+,-,+,-,+,@; P1 +s (strong) on vendor sheet
6,100911,""r""""r"",-,-,+,+,+,+,-,-,-,+,-,+,-,+,+,+,-,+,+,-,+,+,+,+,+,+,-,+,@
7,334531,rr,-,-,-,+,+,+,-,-,+,+,-,+,NT,+,-,+,+,+,+,-,+,+,-,+,-,+,-,+,@
8,307261,rr,-,-,-,+,+,+,-,-,-,+,-,+,-,+,+,-,+,+,+,+,-,-,+,+,+,+,-,+,@
9,312585,rr,-,-,-,+,+,+,-,-,-,+,-,+,NT,+,-,+,-,+,+,-,-,+,+,-,+,+,+,+,
10,317064,rr,-,-,-,+,+,+,-,-,-,+,-,+,NT,+,-,+,+,-,-,-,-,-,+,-,+,-,-,+,
11,323502,R1R1,+,+,-,-,+,-,-,-,+,+,-,+,NT,+,-,+,+,+,+,-,+,+,+,-,+,+,-,+,HLA+; P1 +s (strong) on vendor sheet";

    [Fact]
    public void ATranscribedOrthoSheet_ImportsInactive_WithItsUntestedCellsKept()
    {
        using var iso = new IsolatedDatabase();
        var parsed = PanelCsvService.ImportBytes(Encoding.UTF8.GetBytes(OrthoCsv), "ortho.csv");
        Assert.Empty(parsed.Errors);
        Assert.Equal(11, parsed.Cells.Count);
        var outcome = new LabPanelImportService(iso.Db).Import(parsed, new LabPanelImportRequest
        {
            Name = "Resolve Panel A", LotNumber = "VRA524", Vendor = "Ortho", ExpirationDate = "2026-12-22",
            NumCells = 11, StartCell = 1,
        });
        Assert.False(iso.Db.GetPanel(outcome.PanelId)!.IsActive); // reviewed before use
        var cells = iso.Db.GetPanelCells(outcome.PanelId);
        Assert.Equal(AntigenConstants.AntigenNotTested, cells.Single(c => c.CellNumber == "3").Antigens["V"]);
        Assert.Equal(AntigenConstants.AntigenNotTested, cells.Single(c => c.CellNumber == "1").Antigens["Jsa"]);
        Assert.Equal("-", cells.Single(c => c.CellNumber == "5").Antigens["Jsa"]);
        Assert.Equal("R1wR1", cells.Single(c => c.CellNumber == "1").RhPhenotype);
        Assert.Equal("334637", cells.Single(c => c.CellNumber == "1").DonorId);
    }

    [Fact]
    public void AScannedPdf_SaysItIsAPicture()
    {
        Assert.Equal(VendorAntigramParser.ScannedPdfMessage, VendorAntigramParser.DescribeMissingHeader("", 1));
        Assert.Contains("scanned image", VendorAntigramParser.ScannedPdfMessage);
        // A text PDF with no antigen table keeps the general message.
        Assert.NotEqual(VendorAntigramParser.ScannedPdfMessage, VendorAntigramParser.DescribeMissingHeader("Lot 123", 1));
    }
}
