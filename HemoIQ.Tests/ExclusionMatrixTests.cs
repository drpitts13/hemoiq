using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>#27: the Analysis tab's exclusion heat map, built from an analysis result without re-running it.</summary>
[Collection("PersistentDatabase")]
public class ExclusionMatrixTests
{
    private static PanelCell Cell(string number, params (string Antigen, string Value)[] typing)
    {
        var cell = new PanelCell { CellNumber = number, PanelId = 1 };
        foreach (var (ag, v) in typing) cell.SetAntigen(ag, v);
        return cell;
    }

    private static Reaction Rx(string cell, string ahg, string c37 = "0") =>
        new() { CellNumber = cell, IS = "0", C37 = c37, AHG = ahg, CC = ReactionGrade.IsPositive(ahg) ? "NT" : "2+" };

    private static MatrixRunInput Run(int runId, CellTreatment treatment, IEnumerable<PanelCell> cells, params Reaction[] reactions) =>
        new(new PanelRun { RunId = runId, PanelId = 1, PanelName = "P", CellTreatment = treatment },
            "P", cells.ToList(), reactions.ToDictionary(r => r.CellNumber, r => r));

    /// <summary>Anti-E suspected, anti-K ruled out on cell 3 (homozygous), cell 4 left out for dosage.</summary>
    private static (AnalysisResult Result, MatrixRunInput Untreated) Scenario()
    {
        var cells = new[]
        {
            Cell("1", ("E", "+"), ("e", "+"), ("K", "-"), ("k", "+")),
            Cell("2", ("E", "+"), ("e", "-"), ("K", "-"), ("k", "+")),
            Cell("3", ("E", "-"), ("e", "+"), ("K", "+"), ("k", "-")),
            Cell("4", ("E", "-"), ("e", "+"), ("K", "+"), ("k", "+")),
            Cell("5", ("E", "+"), ("e", "+"), ("K", "-"), ("k", "+")),
            Cell("6", ("E", "-"), ("e", "+"), ("K", "-"), ("k", "+")),
            Cell("7", ("E", "+"), ("e", "+"), ("K", "-"), ("k", "+")),
            Cell("AC"),
        };
        var run = Run(1, CellTreatment.None, cells,
            Rx("1", "3+"), Rx("2", "4+"), Rx("3", "0"), Rx("4", "0"), Rx("5", "0"), Rx("6", "2+"));
        var result = new AnalysisResult
        {
            SpecimenId = "HM-1",
            Suspected = { ["anti-E"] = 0.9 },
            RuledOut = { ["anti-K"] = 1 },
            RuleoutEvaluations =
            {
                new RuleoutEvaluation
                {
                    Antibody = "anti-K", Antigen = "K", ObservedCount = 1, RequiredCount = 3,
                    Cells = { new RuleoutDetail { RunId = 1, CellNumber = "3", Antigen = "K" } },
                    DosageExcludedCells = { new RuleoutDetail { RunId = 1, CellNumber = "4", Antigen = "K" } },
                },
            },
        };
        return (result, run);
    }

    private static MatrixCell Box(ExclusionMatrixResult m, string cell, string antigen, int run = 1) =>
        m.Rows.Single(r => r.RunId == run && r.CellNumber == cell).Cells.Single(c => c.Antigen == antigen);

    [Fact]
    public void Rows_AreCellsPerRun_AndColumnsTheTypedAntigensInOrder()
    {
        var (result, run) = Scenario();
        var m = ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens);
        Assert.Equal(new[] { "E", "e", "K", "k" }, m.Antigens.Where(a => a is "E" or "e" or "K" or "k"));
        Assert.Equal(4, m.Antigens.Count);
        Assert.Equal(7, m.Rows.Count); // the autocontrol is not a panel cell
        Assert.Equal(new[] { "anti-E" }, m.Suspects);
    }

    [Fact]
    public void RuleOutCells_AreCrossed_AndDosageExcludedCells_AreNotEvaluable()
    {
        var (result, run) = Scenario();
        var m = ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens);

        var ruled = Box(m, "3", "K");
        Assert.Equal(MatrixRole.RuledOut, ruled.Role);
        Assert.Equal("++ ✕", ruled.Text);
        Assert.Equal(MatrixZygosity.Homozygous, ruled.Zygosity);
        Assert.Contains("counted toward ruling out anti-K (1 of 3 needed)", ruled.Why);

        var dosage = Box(m, "4", "K");
        Assert.Equal(MatrixRole.NotEvaluable, dosage.Role);
        Assert.Equal(MatrixZygosity.Heterozygous, dosage.Zygosity);
        Assert.Contains("needs homozygous cells", dosage.Why);
    }

    [Fact]
    public void SuspectBoxes_AreConsistentOrConflicting()
    {
        var (result, run) = Scenario();
        var m = ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens);

        Assert.Equal(MatrixRole.Consistent, Box(m, "1", "E").Role);   // E+ reactive
        Assert.Equal("+ ✓", Box(m, "1", "E").Text);
        Assert.Equal("++ ✓", Box(m, "2", "E").Text);                  // E+ e- homozygous
        Assert.Equal(MatrixRole.Consistent, Box(m, "3", "E").Role);   // E- nonreactive
        Assert.Equal(MatrixRole.Conflicting, Box(m, "5", "E").Role);  // E+ nonreactive
        Assert.Contains("weak antibody may show dosage", Box(m, "5", "E").Why);

        var unexplained = m.Rows.Single(r => r.CellNumber == "6");    // E- but reactive
        Assert.Equal(MatrixRole.Conflicting, unexplained.ReactivityRole);
        Assert.Equal("2+ AHG !", unexplained.Reactivity);
        Assert.Equal(MatrixRole.Conflicting, Box(m, "6", "E").Role);
        Assert.Equal("3+ AHG", m.Rows.Single(r => r.CellNumber == "1").Reactivity);
    }

    [Fact]
    public void UngradedCells_AreNotEvaluable()
    {
        var (result, run) = Scenario();
        var m = ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens);
        var row = m.Rows.Single(r => r.CellNumber == "7");
        Assert.Equal("NT", row.Reactivity);
        Assert.All(row.Cells, c => Assert.Equal(MatrixRole.NotEvaluable, c.Role));
        Assert.All(row.Cells, c => Assert.EndsWith(ExclusionMatrix.NotEvaluableSymbol, c.Text));
    }

    [Fact]
    public void AntigenDestroyedByTheCellTreatment_IsNotEvaluable()
    {
        var (result, _) = Scenario();
        var cells = new[] { Cell("1", ("Fya", "+"), ("Fyb", "-"), ("E", "+")) };
        var ficin = Run(2, CellTreatment.Ficin, cells, Rx("1", "0"));
        var m = ExclusionMatrix.Build(result, new[] { ficin }, AntigenConstants.AllKnownAntigens);
        var fya = Box(m, "1", "Fya", run: 2);
        Assert.Equal(MatrixRole.NotEvaluable, fya.Role);
        Assert.Contains("destroyed", fya.Why);
    }

    [Fact]
    public void PartnerNotTyped_ShowsUnknownZygosity()
    {
        var (result, _) = Scenario();
        var run = Run(1, CellTreatment.None, new[] { Cell("1", ("Jka", "+")) }, Rx("1", "0"));
        var m = ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens);
        var jka = Box(m, "1", "Jka");
        Assert.Equal(MatrixZygosity.Unknown, jka.Zygosity);
        Assert.StartsWith("+?", jka.Text);
    }

    [Fact]
    public void ViewModel_ShowsColourSymbolAndReason()
    {
        var (result, run) = Scenario();
        var vm = new ExclusionMatrixViewModel();
        vm.Show(ExclusionMatrix.Build(result, new[] { run }, AntigenConstants.AllKnownAntigens));
        Assert.Equal(7, vm.Rows.Count);
        Assert.Contains("suspected: anti-E", vm.Summary);
        var ruled = vm.Rows.Single(r => r.CellNumber == "3").Cells[vm.Antigens.IndexOf("K")];
        Assert.True(ruled.IsRuledOut);
        Assert.True(ruled.IsBold); // homozygous
        Assert.Equal(ExclusionMatrixPalette.Background(MatrixRole.RuledOut, true), ruled.Background);
        Assert.NotEqual(ExclusionMatrixPalette.Background(MatrixRole.RuledOut, false), ruled.Background);
        Assert.Contains("✕", ExclusionMatrixViewModel.LegendText);
        vm.Clear();
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void FromASavedAnalysis_TheMatrixAgreesWithTheRuleOuts()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("HM-DB", "serum", null);
        var panelId = iso.Db.AddPanel("HM panel", "L1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel("HM-DB", panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction("HM-DB", panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction("HM-DB", panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction("HM-DB", panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction("HM-DB", panelId, "4", "0", "0", "0", "2+");
        var result = iso.Analyzer.AnalyzeSpecimen("HM-DB", updateDb: false);

        var inputs = iso.Db.GetAllSpecimenRuns("HM-DB").Select(r => new MatrixRunInput(r, r.PanelName,
            iso.Db.GetPanelCells(r.PanelId), iso.Db.GetReactions(r.RunId).ToDictionary(x => x.CellNumber, x => x))).ToList();
        var m = ExclusionMatrix.Build(result, inputs, AntigenConstants.AllKnownAntigens);

        var crossed = m.Rows.SelectMany(r => r.Cells.Where(c => c.Role == MatrixRole.RuledOut).Select(c => (r.RunId, r.CellNumber, c.Antigen))).ToHashSet();
        var expected = result.RuleoutEvaluations.SelectMany(e => e.Cells.Select(d => (d.RunId, d.CellNumber, d.Antigen.Length > 0 ? d.Antigen : e.Antigen))).ToHashSet();
        Assert.Equal(expected, crossed);
        Assert.NotEmpty(crossed);
    }
}
