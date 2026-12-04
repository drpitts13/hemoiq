using HemoIQ.Data;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Copying a panel takes the source's cells in order and numbers them from the new panel's Start cell: with Start 1
/// the copy is 1..11 exactly as the source; with Start 12, source cell 1 becomes 12, cell 2 becomes 13, and so on.
/// The copy is refused, before anything is created, when the cell counts differ.
/// </summary>
public class PanelCopyNumberingTests
{
    private static readonly string[] Bits = { "D", "C", "E", "c" };

    // Each source cell carries its own number in binary across D, C, E and c, so a test can tell which cell is which.
    private static int SourcePanel(IsolatedDatabase iso, int cells)
    {
        var src = iso.Db.AddPanel("S", "L-S", "V", cells, null, true, startTypedNegative: true);
        foreach (var cell in iso.Db.GetPanelCells(src).Where(c => c.CellNumber != "AC"))
        {
            var n = int.Parse(cell.CellNumber);
            for (int b = 0; b < Bits.Length; b++)
                if ((n >> b & 1) == 1) iso.Db.UpdatePanelCellAntigen(cell.Id, Bits[b], "+");
        }
        return src;
    }

    private static int Encoded(HemoIQ.Models.PanelCell cell)
    {
        int n = 0;
        for (int b = 0; b < Bits.Length; b++)
            if (cell.Antigens.TryGetValue(Bits[b], out var v) && v == "+") n |= 1 << b;
        return n;
    }

    [Fact]
    public void ACopy_KeepsTheCellsInOrder()
    {
        using var iso = new IsolatedDatabase();
        var src = SourcePanel(iso, 11);
        var tgt = iso.Db.AddPanel("T", "L-T", "V", 11, null, true, isActive: false);
        iso.Db.CopyPanelCells(src, tgt);

        var cells = iso.Db.GetPanelCells(tgt);
        Assert.Equal(Enumerable.Range(1, 11).Select(i => i.ToString()).Append("AC"), cells.Select(c => c.CellNumber));
        foreach (var cell in cells.Where(c => c.CellNumber != "AC"))
            Assert.Equal(int.Parse(cell.CellNumber), Encoded(cell));
    }

    [Fact]
    public void ACopyStartingAt12_PutsSourceCell1InCell12_AndSoOn()
    {
        using var iso = new IsolatedDatabase();
        var src = SourcePanel(iso, 11);
        var tgt = iso.Db.AddPanel("T", "L-T", "V", 11, null, true, startCell: 12, isActive: false);
        iso.Db.CopyPanelCells(src, tgt);

        var cells = iso.Db.GetPanelCells(tgt);
        Assert.Equal(Enumerable.Range(12, 11).Select(i => i.ToString()).Append("AC"), cells.Select(c => c.CellNumber));
        foreach (var cell in cells.Where(c => c.CellNumber != "AC"))
            Assert.Equal(int.Parse(cell.CellNumber) - 11, Encoded(cell)); // 12 holds source cell 1, 22 holds 11
    }

    [Fact]
    public void ACopyFromAPanelStartingAt12_NumbersFromTheNewStart()
    {
        using var iso = new IsolatedDatabase();
        var src = iso.Db.AddPanel("S", "L-S", "V", 3, null, false, startCell: 12, startTypedNegative: true);
        var first = iso.Db.GetPanelCells(src).Single(c => c.CellNumber == "12");
        iso.Db.UpdatePanelCellAntigen(first.Id, "K", "+");
        var tgt = iso.Db.AddPanel("T", "L-T", "V", 3, null, false, isActive: false);
        iso.Db.CopyPanelCells(src, tgt);

        var cells = iso.Db.GetPanelCells(tgt);
        Assert.Equal(new[] { "1", "2", "3" }, cells.Select(c => c.CellNumber));
        Assert.Equal("+", cells[0].Antigens["K"]);
    }

    [Fact]
    public void TheAutocontrol_FollowsTheNewPanelsSetting()
    {
        using var iso = new IsolatedDatabase();
        var src = SourcePanel(iso, 3);
        var noAc = iso.Db.AddPanel("T1", "L-T1", "V", 3, null, false, isActive: false);
        iso.Db.CopyPanelCells(src, noAc);
        Assert.DoesNotContain(iso.Db.GetPanelCells(noAc), c => c.CellNumber == "AC");

        var srcNoAc = iso.Db.AddPanel("S2", "L-S2", "V", 3, null, false, startTypedNegative: true);
        var withAc = iso.Db.AddPanel("T2", "L-T2", "V", 3, null, true, isActive: false);
        iso.Db.CopyPanelCells(srcNoAc, withAc);
        Assert.Single(iso.Db.GetPanelCells(withAc), c => c.CellNumber == "AC");
    }

    [Fact]
    public void DifferentCellCounts_AreRefused_AndTheNewPanelIsUntouched()
    {
        using var iso = new IsolatedDatabase();
        var src = SourcePanel(iso, 11);
        var tgt = iso.Db.AddPanel("T", "L-T", "V", 10, null, false, isActive: false);
        var ex = Assert.Throws<InvalidOperationException>(() => iso.Db.CopyPanelCells(src, tgt));
        Assert.Equal(DatabaseService.CopyCellCountMismatch(11, 10), ex.Message);
        Assert.Contains("set Number of cells to 11", ex.Message);
        Assert.Equal(10, iso.Db.GetPanelCells(tgt).Count);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact]
    public void TheCopyCommand_ChecksTheCountBeforeCreatingThePanel()
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "ViewModels", "PanelsViewModel.cs"));
        var body = src[src.IndexOf("private void CopyPanel()")..];
        var check = body.IndexOf("CopyCellCountMismatch(");
        Assert.True(check > 0 && check < body.IndexOf("_db.AddPanel("));
    }

    [Fact]
    public void TheAntigram_CannotBeSortedOutOfCellOrder()
    {
        // A header-click sort stayed on the grid after its column was rebuilt, so the next panel (a fresh copy, say)
        // showed its cells as 4, 1, 8, 3, 9 ... The antigram always reads in cell order.
        var xaml = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Views", "PanelsView.xaml"));
        var grid = xaml[xaml.IndexOf("x:Name=\"AntigenGrid\"")..];
        grid = grid[..grid.IndexOf('>')];
        Assert.Contains("CanUserSortColumns=\"False\"", grid);
    }
}
