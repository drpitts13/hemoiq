using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The Reactions grid's antigen headers show what is ruled out for the specimen while grades are being entered.
/// A nonreactive antigen-positive cell on any panel attached to the specimen counts, so a rule-out made on one panel
/// shows on the headers of all of them, and grades typed but not yet saved count at once.
/// </summary>
public class LiveRuleoutHeaderTests
{
    private static readonly List<Rule> NoRules = new();

    private sealed class Specimen : IDisposable
    {
        public readonly IsolatedDatabase Iso = new();
        public Specimen() => Iso.Db.AddSpecimen("LR-1", "serum", null);

        /// <summary>A panel typed negative everywhere except the given (cell, antigen) positives.</summary>
        public int Panel(string name, params (string Cell, string Antigen)[] positives)
        {
            var id = Iso.Db.AddPanel(name, "L-" + name, "V", 3, null, false, startTypedNegative: true);
            foreach (var (cellNo, ag) in positives)
            {
                var cell = Iso.Db.GetPanelCells(id).Single(c => c.CellNumber == cellNo);
                Iso.Db.UpdatePanelCellAntigen(cell.Id, ag, "+");
            }
            Iso.Db.LinkSpecimenPanel("LR-1", id);
            return id;
        }

        public int Run(int panel, CellTreatment cells = CellTreatment.None, SerumTreatment serum = SerumTreatment.None) =>
            Iso.Db.AddPanelRun("LR-1", panel, cells, serum, $"{cells}/{serum}");

        public void Grade(int run, string cell, string ahg, string cc = "2+") =>
            Iso.Db.SaveReaction(run, cell, "0", "0", ahg, cc);

        public LiveRuleoutRun Evidence(int runId, string panelName)
        {
            var run = Iso.Db.GetPanelRun(runId)!;
            var ctx = new RunContext(run, Iso.Db.GetPanelExtraAntigens(run.PanelId), Iso.Db.GetPanelTypedAntigens(run.PanelId));
            return new LiveRuleoutRun(ctx, panelName, Iso.Db.GetPanelCells(run.PanelId), Iso.Db.GetReactions(runId));
        }

        public void Dispose() => Iso.Dispose();
    }

    [Fact]
    public void ARuleOutOnOnePanel_IsARuleOutForTheSpecimen_AndNamesItsSource()
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "K"));
        var b = s.Panel("Panel B");
        var runA = s.Run(a);
        var runB = s.Run(b);
        s.Grade(runA, "1", "0");
        s.Grade(runB, "1", "2+");

        var summary = LiveRuleouts.Compute(new[] { s.Evidence(runA, "Panel A"), s.Evidence(runB, "Panel B") }, NoRules, 1);

        // One specimen-wide set: the grid shows it on the headers of whichever panel is open.
        Assert.Contains("K", summary.RuledOut);
        var note = summary.Describe("K");
        Assert.StartsWith("anti-K ruled out for this specimen: 1 nonreactive K+ cell(s), 1 required.", note);
        Assert.Contains("Panel A", note);
        Assert.Contains("cell 1", note);
        Assert.Contains("Confirm on the Analysis tab.", note);
    }

    [Fact]
    public void CellsOnDifferentPanels_AddUpToTheRequiredCount()
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "K"));
        var b = s.Panel("Panel B", ("2", "K"));
        var runA = s.Run(a);
        var runB = s.Run(b);
        s.Grade(runA, "1", "0");
        s.Grade(runB, "2", "0");

        Assert.DoesNotContain("K", LiveRuleouts.Compute(new[] { s.Evidence(runA, "Panel A") }, NoRules, 2).RuledOut);
        var onlyA = LiveRuleouts.Compute(new[] { s.Evidence(runA, "Panel A") }, NoRules, 2);
        Assert.StartsWith("anti-K: 1 of 2 required nonreactive K+ cell(s) so far.", onlyA.Describe("K"));
        var both = LiveRuleouts.Compute(new[] { s.Evidence(runA, "Panel A"), s.Evidence(runB, "Panel B") }, NoRules, 2);
        Assert.Contains("K", both.RuledOut);
    }

    [Fact]
    public void UnsavedGradesOnScreen_CountAtOnce_AndAreMarkedUnsaved()
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "K"));
        var runA = s.Run(a);
        s.Grade(runA, "1", "1+"); // saved reactive
        var saved = s.Evidence(runA, "Panel A");
        Assert.DoesNotContain("K", LiveRuleouts.Compute(new[] { saved }, NoRules, 1).RuledOut);

        var onScreen = new[] { LiveRuleouts.ToReaction(runA, "1", "0", "0", "0", "2+", new Dictionary<string, string>()) };
        var live = LiveRuleouts.Compute(new[] { saved.WithReactions(onScreen, unsaved: true) }, NoRules, 1);
        Assert.Contains("K", live.RuledOut);
        Assert.Contains("cell 1 (unsaved)", live.Describe("K"));
        Assert.Contains("Includes grades not saved yet.", live.Describe("K"));
    }

    [Theory]
    [InlineData("1+", "2+")] // reactive
    [InlineData("NT", "NT")] // not tested
    [InlineData("0", "0")]   // check cell failed: the AHG 0 is invalid
    public void OnlyAValidNegative_Counts(string ahg, string cc)
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "K"));
        var run = s.Run(a);
        s.Grade(run, "1", ahg, cc);
        Assert.DoesNotContain("K", LiveRuleouts.Compute(new[] { s.Evidence(run, "Panel A") }, NoRules, 1).RuledOut);
    }

    [Fact]
    public void AnAntigenDestroyedByTheCellTreatment_DoesNotCount()
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "Fya"), ("1", "K"));
        var run = s.Run(a, cells: CellTreatment.Ficin);
        s.Grade(run, "1", "0");
        var summary = LiveRuleouts.Compute(new[] { s.Evidence(run, "Panel A") }, NoRules, 1);
        Assert.DoesNotContain("Fya", summary.RuledOut); // ficin destroys Fya
        Assert.Contains("K", summary.RuledOut);
    }

    [Fact]
    public void AnAntibodyAdsorbedFromTheSerum_IsNotRuledOutByThatAliquot()
    {
        using var s = new Specimen();
        var a = s.Panel("Panel A", ("1", "C"), ("1", "K"));
        var run = s.Run(a, serum: SerumTreatment.AlloAdsorptionR1R1); // removes anti-C
        s.Grade(run, "1", "0");
        var summary = LiveRuleouts.Compute(new[] { s.Evidence(run, "Panel A") }, NoRules, 1);
        Assert.DoesNotContain("C", summary.RuledOut);
        Assert.Contains("K", summary.RuledOut);
    }

    private static string Source(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(new[] { dir!.FullName, "HemoIQ" }.Concat(parts).ToArray()));
    }

    [Fact]
    public void EachGradeEdit_UpdatesTheHeaders_FromTheGradesOnScreen()
    {
        var src = Source("ViewModels", "ReactionsViewModel.cs");
        var edited = src[src.IndexOf("private void OnGradeEdited()")..];
        edited = edited[..edited.IndexOf("private bool _restoringDraft;")];
        Assert.Contains("UpdateLiveRuleouts();", edited);

        var update = src[src.IndexOf("public void UpdateLiveRuleouts()")..];
        update = update[..update.IndexOf("private void SetLiveRuleouts(")];
        Assert.Contains("runId == _rowsRunId", update);
        Assert.Contains("LiveRuleouts.Compute(", update);

        var refresh = src[src.IndexOf("public void RefreshRuledOutAntigens()")..];
        refresh = refresh[..refresh.IndexOf("public void UpdateLiveRuleouts()")];
        Assert.Contains("GetAllSpecimenReactions(SelectedSpecimen.AccessionNumber)", refresh); // every panel's runs
    }

    [Fact]
    public void HideRuledOut_FollowsSavedGradesOnly_SoAColumnDoesNotVanishMidEntry()
    {
        var src = Source("ViewModels", "ReactionsViewModel.cs");
        Assert.Contains("if (!_gradesDirty && !summary.RuledOut.SetEquals(HiddenRuledOutAntigens))", src);
        var view = Source("Views", "ReactionsView.xaml.cs");
        Assert.Contains("bool ruledOut = _vm.HiddenRuledOutAntigens.Contains(ag);", view);
    }

    [Fact]
    public void TheHeaderTooltip_ShowsTheRuleoutSources()
    {
        var view = Source("Views", "ReactionsView.xaml.cs");
        Assert.Contains("header.RuleoutNote = _vm.RuledOutNotes.TryGetValue(ag, out var note)", view);
        Assert.DoesNotContain("Ruled out for this specimen\"/>", Source("Views", "ReactionsView.xaml"));
    }
}
