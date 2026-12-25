using System.Collections.ObjectModel;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// The pure pieces split out of ReactionsViewModel: ruled-out column headers, the treatment banner,
/// the tab's prompts, and the grid filter.
/// </summary>
public class ReactionsExtractedLogicTests
{
    private static PanelCell Cell(string number, params (string Antigen, string Value)[] typing)
    {
        var cell = new PanelCell { CellNumber = number };
        foreach (var (antigen, value) in typing)
            cell.SetAntigen(antigen, value);
        return cell;
    }

    private static Reaction Negative(string cell) => new() { CellNumber = cell, IS = "0", C37 = "0", AHG = "0", CC = "2+" };
    private static Reaction Positive(string cell) => new() { CellNumber = cell, IS = "0", C37 = "0", AHG = "3+", CC = "NT" };

    private static RunRuleoutInput Run(IReadOnlyList<PanelCell> cells, IReadOnlyList<Reaction> reactions,
        CellTreatment treatment = CellTreatment.None) =>
        new(new RunContext(new PanelRun { RunId = 1, CellTreatment = treatment }),
            cells.ToDictionary(c => c.CellNumber), reactions);

    [Fact]
    public void RuledOutColumns_CountHomozygousNonreactiveCells_AgainstTheLabDefault()
    {
        var cells = new[] { "1", "2", "3" }.Select(n => Cell(n, ("K", "+"), ("k", "-"))).ToList();
        var three = Run(cells, cells.Select(c => Negative(c.CellNumber)).ToList());
        var two = Run(cells, cells.Take(2).Select(c => Negative(c.CellNumber)).ToList());

        Assert.Contains("K", RuledOutAntigenColumns.Compute(new[] { three }, new List<Rule>(), 3));
        Assert.DoesNotContain("K", RuledOutAntigenColumns.Compute(new[] { two }, new List<Rule>(), 3));
        Assert.Contains("K", RuledOutAntigenColumns.Compute(new[] { two }, new List<Rule>(), 2));
        // K and k are different antigens: k is typed negative on every cell, so it is never ruled out.
        Assert.DoesNotContain("k", RuledOutAntigenColumns.Compute(new[] { three }, new List<Rule>(), 1));
    }

    [Fact]
    public void RuledOutColumns_CountAcrossRuns_AndIgnoreReactiveCellsAndTheAutocontrol()
    {
        var cells = new[] { "1", "2", "AC" }.Select(n => Cell(n, ("K", "+"), ("k", "-"))).ToList();
        var first = Run(cells, new[] { Negative("1"), Positive("2"), Negative("AC") });
        var second = Run(cells, new[] { Negative("1"), Negative("2") });

        Assert.DoesNotContain("K", RuledOutAntigenColumns.Compute(new[] { first }, new List<Rule>(), 2));
        Assert.Contains("K", RuledOutAntigenColumns.Compute(new[] { first, second }, new List<Rule>(), 3));
    }

    [Fact]
    public void RuledOutColumns_HeterozygousCellsCount_OnlyWhenARuleAllowsThem()
    {
        var cells = new[] { "1", "2", "3" }.Select(n => Cell(n, ("Jka", "+"), ("Jkb", "+"))).ToList();
        var run = Run(cells, cells.Select(c => Negative(c.CellNumber)).ToList());
        var allow = new List<Rule> { new() { Antibody = "anti-Jka", HeterozygousOk = true } };

        Assert.DoesNotContain("Jka", RuledOutAntigenColumns.Compute(new[] { run }, new List<Rule>(), 3));
        Assert.Contains("Jka", RuledOutAntigenColumns.Compute(new[] { run }, allow, 3));
        Assert.True(RuledOutAntigenColumns.CanRuleOutAntigen("Jka", cells[0], allow));
        Assert.False(RuledOutAntigenColumns.CanRuleOutAntigen("Jka", cells[0], new List<Rule>()));
    }

    [Fact]
    public void RuledOutColumns_ARuleCanRaiseTheRequiredCount()
    {
        var cells = new[] { "1", "2", "3" }.Select(n => Cell(n, ("K", "+"), ("k", "-"))).ToList();
        var run = Run(cells, cells.Select(c => Negative(c.CellNumber)).ToList());
        var strict = new List<Rule> { new() { Antibody = "anti-K", MinRuleoutCount = 4 } };
        Assert.DoesNotContain("K", RuledOutAntigenColumns.Compute(new[] { run }, strict, 3));
    }

    [Fact]
    public void RuledOutColumns_SkipAntigensTheCellTreatmentDestroys()
    {
        var cells = new[] { "1", "2", "3" }.Select(n => Cell(n, ("K", "+"), ("k", "-"))).ToList();
        var dtt = Run(cells, cells.Select(c => Negative(c.CellNumber)).ToList(), CellTreatment.DTT);
        Assert.DoesNotContain("K", RuledOutAntigenColumns.Compute(new[] { dtt }, new List<Rule>(), 3));
    }

    [Fact]
    public void TreatmentBanner_IsEmpty_ForNoRunOrAnUntreatedRun()
    {
        Assert.Equal("", TreatmentBanner.For(null, new[] { "K" }).Text);
        var untreated = TreatmentBanner.For(new PanelRun(), new[] { "K" });
        Assert.Equal("", untreated.Text);
        Assert.Empty(untreated.DestroyedAntigens);
        Assert.Empty(untreated.NonInterpretablePhases);
    }

    [Fact]
    public void TreatmentBanner_NamesDestroyedAntigensAndSuppressedPhases()
    {
        var run = new PanelRun { CellTreatment = CellTreatment.DTT, SerumTreatment = SerumTreatment.Prewarmed };
        var banner = TreatmentBanner.For(run, new[] { "K", "k", "E" });

        Assert.StartsWith(run.DisplayLabel, banner.Text, StringComparison.Ordinal);
        Assert.Contains("Destroyed antigens: K", banner.Text, StringComparison.Ordinal);
        Assert.Contains("Non-interpretable phases: IS", banner.Text, StringComparison.Ordinal);
        Assert.Contains("K", banner.DestroyedAntigens);
        Assert.DoesNotContain("E", banner.DestroyedAntigens);
        Assert.Equal(new[] { "IS" }, banner.NonInterpretablePhases);
    }

    [Fact]
    public void ReactionMessages_DescribeTheRunAndTheInactiveItem()
    {
        Assert.Equal("2026-002 (Panel A, Untreated)", ReactionMessages.UnsavedGradesDescription("2026-002", "Panel A", "Untreated"));
        Assert.Equal("2026-002 (panel, run)", ReactionMessages.UnsavedGradesDescription("2026-002", null, null));
        Assert.StartsWith("Cannot save reactions: the selected panel is inactive.", ReactionMessages.InactiveItem("save", false), StringComparison.Ordinal);
        Assert.StartsWith("Cannot load reactions: the selected specimen is inactive.", ReactionMessages.InactiveItem("load", true), StringComparison.Ordinal);
        Assert.Equal("Saved grades for 3 of 11 cells.", ReactionMessages.SavedGrades(3, 11));
        Assert.Equal("Added run: Ficin-treated", ReactionMessages.AddedRun("Ficin-treated", 0));
        Assert.Equal("Added run: Ficin-treated (copied 11 cell grades).", ReactionMessages.AddedRun("Ficin-treated", 11));
    }

    [Fact]
    public void ReactionMessages_ChangeReasonPrompt_ListsAtMostTwelveChanges()
    {
        var changes = Enumerable.Range(1, 15).Select(i => $"cell {i} AHG 0 → 2+").ToList();
        var prompt = ReactionMessages.ChangeReasonPrompt(changes);
        Assert.Contains("cell 12 AHG", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("cell 13 AHG", prompt, StringComparison.Ordinal);
        Assert.Contains("… and 3 more", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("more", ReactionMessages.ChangeReasonPrompt(changes.Take(2).ToList()), StringComparison.Ordinal);
    }

    [Fact]
    public void ReactionMessages_DraftRecoveryText()
    {
        var draft = new ReactionDraft { RunDescription = "2026-002 (Panel A, Untreated)", Operator = "DP" };
        var row = new ReactionDraftRow { Cell = "3", IS = "0", C37 = "0", AHG = "2+", CC = "NT" };
        row.Extra["PEG"] = "1+";

        Assert.Equal("Cell 3: IS 0, 37°C 0, AHG 2+, CC NT, PEG 1+", ReactionMessages.DescribeDraftRow(row));
        Assert.Contains("for 1 cell(s) of 2026-002 (Panel A, Untreated), last edited 2026-01-02 10:30 by DP",
            ReactionMessages.DraftRestorePrompt(draft, "2026-01-02 10:30", 1), StringComparison.Ordinal);
        draft.Operator = "";
        Assert.DoesNotContain(" by ", ReactionMessages.DraftRestorePrompt(draft, "x", 1), StringComparison.Ordinal);
        Assert.Contains("Cell 3: IS 0", ReactionMessages.DraftBehindConfirmedId(draft, "x", new[] { row }), StringComparison.Ordinal);
        Assert.Equal("not a date", ReactionMessages.DraftLastEdited("not a date"));
        var local = new DateTime(2026, 3, 4, 5, 6, 0, DateTimeKind.Local);
        Assert.Equal("2026-03-04 05:06", ReactionMessages.DraftLastEdited(local.ToUniversalTime().ToString("o")));
    }

    private static ReactionRow Row(string number, string ahg, params (string Antigen, string Value)[] typing)
    {
        var cell = Cell(number, typing);
        var rxn = new Reaction { CellNumber = number, IS = "0", C37 = "0", AHG = ahg, CC = "NT" };
        return new ReactionRow(cell, rxn, new List<Rule>(), new RunContext(new PanelRun()));
    }

    [Fact]
    public void Filter_ShowsCellsPositiveForTheChosenAntigen_AndDropsAnAntigenNoLongerShown()
    {
        var rows = new ObservableCollection<ReactionRow>
        {
            Row("1", "0", ("E", "+"), ("e", "-")),
            Row("2", "3+", ("E", "-"), ("e", "+")),
            Row("3", "0", ("E", "+"), ("e", "+")),
        };
        var filter = new AntigramFilterViewModel(rows);
        filter.SetAntigenOrder(new[] { "E", "e" });
        Assert.Equal(new[] { AntigramRowFilter.AllCells, "E", "e" }, filter.FilterAntigenChoices);
        Assert.Equal(3, filter.VisibleRows.Count);

        filter.FilterAntigen = "E";
        Assert.True(filter.FilterAntigenIsSpecific);
        Assert.Equal(new[] { "1", "3" }, filter.VisibleRows.Select(r => r.CellNumber));
        Assert.False(string.IsNullOrWhiteSpace(filter.FilterExplanation));

        filter.SetAntigenOrder(new[] { "e" });
        Assert.Equal(AntigramRowFilter.AllCells, filter.FilterAntigen);
        Assert.Equal(3, filter.VisibleRows.Count);
    }

    [Fact]
    public void Filter_ReactiveFirst_ResortsWhenAGradeChanges()
    {
        var rows = new ObservableCollection<ReactionRow> { Row("1", "0"), Row("2", "0"), Row("3", "3+") };
        var filter = new AntigramFilterViewModel(rows) { FilterSort = AntigramRowFilter.SortReactiveFirst };
        Assert.Equal("3", filter.VisibleRows[0].CellNumber);

        rows[1].AHG = "2+";
        filter.OnGradeEdited();
        Assert.Equal("1", filter.VisibleRows.Last().CellNumber);
    }
}
