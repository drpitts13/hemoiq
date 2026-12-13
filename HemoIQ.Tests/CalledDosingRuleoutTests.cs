using System.Text.Json;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Lab setting: when an antibody that can show dosage is called on a specimen (meets the identification rule), a
/// nonreactive cell carrying its antigen, such as an M+N+ cell with anti-M, is not used to rule out other antibodies
/// unless Preferences allows it. Not allowed is the default.
/// </summary>
[Collection("PersistentDatabase")]
public class CalledDosingRuleoutTests
{
    // ── The worked example: dosing anti-M ────────────────────────────────────────────────────────────────────────
    //
    //  cell  M  N  other        reaction
    //   1    +  0               2+   ┐ M+N- (homozygous) react
    //   2    +  0               2+   │
    //   3    +  0               2+   ┘
    //   4    +  +  K, E         0    ┐ M+N+ (heterozygous) do not react: dosage
    //   5    +  +  Jka          0    ┘
    //   6    0  +  Fya          0
    //   7    0  +               0
    //   8    0  +  E            0
    //   9    0  +               0
    //  10    0  +               0
    //
    // anti-M meets 3 + 3 (cells 1-3 reactive M+, cells 6-10 nonreactive M-), so it is called. Cells 4 and 5 are the
    // only nonreactive K+ and Jka+ cells; cell 4 is one of two nonreactive E+ cells; cell 6 is M- and rules out Fya.

    private const string Accession = "DOSE-M";

    private static void SeedAntiM(IsolatedDatabase iso)
    {
        var panel = iso.Db.AddPanel("Dosage panel", "L-DOSE", "V", 10, null, false, startTypedNegative: true);
        var cells = iso.Db.GetPanelCells(panel).ToDictionary(c => c.CellNumber);
        void Pos(string cell, params string[] antigens)
        {
            foreach (var ag in antigens) iso.Db.UpdatePanelCellAntigen(cells[cell].Id, ag, "+");
        }
        Pos("1", "M"); Pos("2", "M"); Pos("3", "M");
        Pos("4", "M", "N", "K", "E");
        Pos("5", "M", "N", "Jka");
        Pos("6", "N", "Fya");
        Pos("7", "N"); Pos("8", "N", "E"); Pos("9", "N"); Pos("10", "N");

        iso.Db.AddSpecimen(Accession, "serum", null);
        iso.Db.LinkSpecimenPanel(Accession, panel);
        var run = iso.Db.AddPanelRun(Accession, panel, CellTreatment.None, SerumTreatment.None, "Untreated");
        foreach (var c in new[] { "1", "2", "3" }) iso.Db.SaveReaction(run, c, "0", "0", "2+", "NT");
        foreach (var c in new[] { "4", "5", "6", "7", "8", "9", "10" }) iso.Db.SaveReaction(run, c, "0", "0", "0", "2+");
    }

    private static AnalysisResult Analyze(bool cellsMayRuleOut, Action<IsolatedDatabase>? configure = null)
    {
        var saved = AppSettings.Current.CalledDosingCellsRuleOutOthers;
        AppSettings.Current.CalledDosingCellsRuleOutOthers = cellsMayRuleOut;
        try
        {
            using var iso = new IsolatedDatabase();
            SeedAntiM(iso);
            configure?.Invoke(iso);
            return iso.Analyzer.AnalyzeSpecimen(Accession, updateDb: false);
        }
        finally
        {
            AppSettings.Current.CalledDosingCellsRuleOutOthers = saved;
        }
    }

    [Fact]
    public void TheDefault_IsNotAllowed()
    {
        Assert.False(new LabSettings().CalledDosingCellsRuleOutOthers);
    }

    [Fact]
    public void TheExample_AntiMIsCalled()
    {
        var result = Analyze(cellsMayRuleOut: false);
        Assert.True(result.SuspectedStatistics["anti-M"].MeetsIdentificationRule);
        Assert.Equal(new[] { "anti-M" }, result.CalledDosingAntibodies);
    }

    [Fact]
    public void NotAllowed_TheMPlusNPlusCells_DoNotRuleOutOtherAntibodies()
    {
        var result = Analyze(cellsMayRuleOut: false);
        Assert.False(result.RuledOut.ContainsKey("anti-K"));   // cell 4 was its only nonreactive K+ cell
        Assert.False(result.RuledOut.ContainsKey("anti-Jka")); // cell 5 was its only nonreactive Jka+ cell
        Assert.DoesNotContain(result.DetailedRuleouts.GetValueOrDefault("anti-E") ?? new(), d => d.CellNumber == "4");
    }

    [Fact]
    public void NotAllowed_CellsWithoutTheCalledAntigen_StillRuleOut()
    {
        var result = Analyze(cellsMayRuleOut: false);
        Assert.True(result.RuledOut.ContainsKey("anti-Fya")); // cell 6 is M-
        Assert.True(result.RuledOut.ContainsKey("anti-E"));   // cell 8 is M- and still counts
        Assert.Equal(1, result.RuledOut["anti-E"]);           // cell 4 does not
    }

    [Fact]
    public void NotAllowed_EachWithheldRuleout_IsListedWithItsCellsAndReason()
    {
        var result = Analyze(cellsMayRuleOut: false);
        var k = Assert.Single(result.GatedRuleouts, g => g.Antibody == "anti-K");
        Assert.Equal("anti-M called (dosage)", k.CellTreatmentLabel);
        Assert.Contains("Nonreactive M+ cell(s) 4 (", k.Reason);
        Assert.Contains("not used to rule out anti-K", k.Reason);
        Assert.Contains("anti-M is called and can show dosage", k.Reason);
        Assert.Contains("Preferences", k.Reason);
        Assert.Contains(result.GatedRuleouts, g => g.Antibody == "anti-Jka" && g.Reason.Contains("5 ("));
        Assert.Contains(result.GatedRuleouts, g => g.Antibody == "anti-E" && g.Reason.Contains("4 ("));
        // Cell 5 also carries N; anti-N is ruled out by the M- cells, and cells 4 and 5 are withheld from it too.
        Assert.Contains(result.GatedRuleouts, g => g.Antibody == "anti-N" && g.Reason.Contains("4 (") && g.Reason.Contains("5 ("));
        Assert.True(result.RuledOut.ContainsKey("anti-N"));
    }

    [Fact]
    public void Allowed_TheSameCells_RuleOutAsBefore()
    {
        var result = Analyze(cellsMayRuleOut: true);
        Assert.True(result.RuledOut.ContainsKey("anti-K"));
        Assert.True(result.RuledOut.ContainsKey("anti-Jka"));
        Assert.Equal(2, result.RuledOut["anti-E"]);
        Assert.Empty(result.CalledDosingAntibodies);
        Assert.DoesNotContain(result.GatedRuleouts, g => g.CellTreatmentLabel.Contains("called (dosage)"));
    }

    [Fact]
    public void NotAllowed_WithholdingNeverRulesOutTheCalledAntibodyItself()
    {
        var result = Analyze(cellsMayRuleOut: false);
        Assert.False(result.RuledOut.ContainsKey("anti-M"));
        Assert.DoesNotContain(result.GatedRuleouts, g => g.Antibody == "anti-M" && g.CellTreatmentLabel.Contains("dosage"));
    }

    [Fact]
    public void ARulesTabCount_IsMetOnlyByCountingCells()
    {
        // anti-E needs two cells: allowed, cells 4 and 8; not allowed, only cell 8.
        void TwoForE(IsolatedDatabase iso) =>
            iso.Db.AddRule("E needs 2", null, "anti-E", null, heterozygousOk: false, minRuleoutCount: 2);
        Assert.True(Analyze(cellsMayRuleOut: true, TwoForE).RuledOut.ContainsKey("anti-E"));
        var notAllowed = Analyze(cellsMayRuleOut: false, TwoForE);
        Assert.False(notAllowed.RuledOut.ContainsKey("anti-E"));
        var ev = notAllowed.RuleoutEvaluations.Single(e => e.Antibody == "anti-E");
        Assert.Equal(1, ev.ObservedCount);
        Assert.Equal(2, ev.RequiredCount);
    }

    [Fact]
    public void AHeterozygousAllowedRule_DoesNotOverrideTheWithholding()
    {
        // The Rules tab decides which antigen-positive cells may count for anti-Jka; the called anti-M still withholds
        // cell 5, its only nonreactive Jka+ cell, unless Preferences allows it.
        void JkaHetOk(IsolatedDatabase iso) =>
            iso.Db.AddRule("Jka het ok", null, "anti-Jka", null, heterozygousOk: true, minRuleoutCount: 1);
        Assert.True(Analyze(cellsMayRuleOut: true, JkaHetOk).RuledOut.ContainsKey("anti-Jka"));
        var notAllowed = Analyze(cellsMayRuleOut: false, JkaHetOk);
        Assert.False(notAllowed.RuledOut.ContainsKey("anti-Jka"));
        Assert.Contains(notAllowed.GatedRuleouts, g => g.Antibody == "anti-Jka" && g.CellTreatmentLabel == "anti-M called (dosage)");
    }

    [Fact]
    public void WithheldAntibodies_StayInTheAnalysis_AsNotRuledOut()
    {
        // Not ruled out, anti-K and anti-Jka are left for the reviewer: they are not listed as ruled out anywhere.
        var result = Analyze(cellsMayRuleOut: false);
        Assert.DoesNotContain(result.RuleoutEvaluations, e => e.Antibody is "anti-K" or "anti-Jka" && e.MeetsCriteria);
    }

    // ── Which antibodies are "called dosing" ───────────────────────────────────────────────────────────────────

    private static Dictionary<string, SuspectedStatistics> Stats(params (string Antibody, bool Meets)[] items) =>
        items.ToDictionary(i => i.Antibody, i => new SuspectedStatistics { MeetsIdentificationRule = i.Meets });

    [Theory]
    [InlineData("C")] [InlineData("c")] [InlineData("E")] [InlineData("e")]
    [InlineData("Jka")] [InlineData("Jkb")] [InlineData("Fya")] [InlineData("Fyb")]
    [InlineData("M")] [InlineData("N")] [InlineData("S")] [InlineData("s")]
    public void RhKiddDuffyAndMns_AreDosingAntigens(string antigen)
    {
        Assert.True(CalledDosingRule.IsDosingAntigen(antigen));
        Assert.Equal(new[] { antigen }, CalledDosingRule.CalledAntigens(Stats(($"anti-{antigen}", true)), new LabSettings()));
    }

    [Theory]
    [InlineData("D")] [InlineData("K")] [InlineData("k")] [InlineData("Lea")] [InlineData("Leb")]
    [InlineData("P1")] [InlineData("Lua")] [InlineData("Kpa")]
    public void OtherAntibodies_DoNotWithholdCells(string antigen)
    {
        Assert.False(CalledDosingRule.IsDosingAntigen(antigen));
        Assert.Empty(CalledDosingRule.CalledAntigens(Stats(($"anti-{antigen}", true)), new LabSettings()));
    }

    [Fact]
    public void DosingAntigens_AreCaseSensitive()
    {
        Assert.True(CalledDosingRule.IsDosingAntigen("c"));
        Assert.False(CalledDosingRule.IsDosingAntigen("JKA"));
        Assert.False(CalledDosingRule.IsDosingAntigen("m"));
    }

    [Fact]
    public void OnlyASuspectMeetingTheIdentificationRule_IsCalled()
    {
        Assert.Empty(CalledDosingRule.CalledAntigens(Stats(("anti-Jka", false)), new LabSettings()));
        Assert.Equal(new[] { "E", "Jka" },
            CalledDosingRule.CalledAntigens(Stats(("anti-Jka", true), ("anti-E", true), ("anti-K", true), ("anti-S", false)),
                new LabSettings()));
    }

    [Fact]
    public void WhenAllowed_NothingIsCalled()
    {
        Assert.Empty(CalledDosingRule.CalledAntigens(Stats(("anti-M", true)),
            new LabSettings { CalledDosingCellsRuleOutOthers = true }));
    }

    // ── When a cell is withheld ──────────────────────────────────────────────────────────────────────────────────

    private static PanelCell Cell(params string[] positives)
    {
        var cell = new PanelCell { CellNumber = "4" };
        foreach (var ag in AntigenConstants.Antigens) cell.Antigens[ag] = "-";
        foreach (var ag in positives) cell.Antigens[ag] = "+";
        return cell;
    }

    private static RunContext Context(CellTreatment cells = CellTreatment.None, SerumTreatment serum = SerumTreatment.None,
        IEnumerable<string>? typed = null) =>
        new(new PanelRun { RunId = 1, PanelId = 1, CellTreatment = cells, SerumTreatment = serum }, null, typed);

    [Fact]
    public void ACellCarryingTheCalledAntigen_IsWithheldFromOtherAntibodies()
    {
        Assert.Equal("M", CalledDosingRule.WithheldBy(Context(), Cell("M", "N", "K"), "K", new[] { "M" }));
    }

    [Fact]
    public void ACellWithoutTheCalledAntigen_IsNotWithheld()
    {
        Assert.Null(CalledDosingRule.WithheldBy(Context(), Cell("N", "K"), "K", new[] { "M" }));
    }

    [Fact]
    public void ACellIsNeverWithheldFromTheCalledAntibodyItself()
    {
        Assert.Null(CalledDosingRule.WithheldBy(Context(), Cell("M", "N"), "M", new[] { "M" }));
    }

    [Fact]
    public void NothingCalled_NothingWithheld()
    {
        Assert.Null(CalledDosingRule.WithheldBy(Context(), Cell("M", "N", "K"), "K", Array.Empty<string>()));
    }

    [Fact]
    public void TwoCalledDosingAntibodies_EitherWithholdsTheCell()
    {
        var called = new[] { "Jka", "M" };
        Assert.Equal("Jka", CalledDosingRule.WithheldBy(Context(), Cell("Jka", "K"), "K", called));
        Assert.Equal("M", CalledDosingRule.WithheldBy(Context(), Cell("M", "K"), "K", called));
        // A cell carrying both is withheld from each called antibody by the other.
        Assert.Equal("M", CalledDosingRule.WithheldBy(Context(), Cell("Jka", "M"), "Jka", called));
        Assert.Equal("Jka", CalledDosingRule.WithheldBy(Context(), Cell("Jka", "M"), "M", called));
    }

    [Fact]
    public void ATreatmentThatDestroysTheCalledAntigen_ExplainsTheNegative_SoTheCellIsNotWithheld()
    {
        // Ficin destroys M: a nonreactive M+ cell on a ficin run says nothing about dosage.
        Assert.Null(CalledDosingRule.WithheldBy(Context(cells: CellTreatment.Ficin), Cell("M", "N", "K"), "K", new[] { "M" }));
        // Ficin does not destroy Jka (it enhances Kidd): the cell is still withheld.
        Assert.Equal("Jka", CalledDosingRule.WithheldBy(Context(cells: CellTreatment.Ficin), Cell("Jka", "K"), "K", new[] { "Jka" }));
    }

    [Fact]
    public void ASerumWithTheCalledAntibodyAdsorbedOut_IsNotWithheld()
    {
        // R1R1 adsorption removes anti-C: its nonreactive C+ cells are explained by the adsorption.
        Assert.Null(CalledDosingRule.WithheldBy(Context(serum: SerumTreatment.AlloAdsorptionR1R1), Cell("C", "K"), "K", new[] { "C" }));
        Assert.Equal("c", CalledDosingRule.WithheldBy(Context(serum: SerumTreatment.AlloAdsorptionR1R1), Cell("c", "K"), "K", new[] { "c" }));
    }

    [Fact]
    public void ACalledAntigenThePanelDoesNotType_DoesNotWithhold()
    {
        var typedWithoutM = AntigenConstants.Antigens.Where(a => a != "M");
        Assert.Null(CalledDosingRule.WithheldBy(Context(typed: typedWithoutM), Cell("M", "K"), "K", new[] { "M" }));
    }

    [Fact]
    public void TheReason_NamesTheCellsTheCalledAntibodyAndTheSetting()
    {
        var reason = CalledDosingRule.Reason("K", "M", new[] { "4 (Untreated)", "5 (Untreated)" });
        Assert.StartsWith("Nonreactive M+ cell(s) 4 (Untreated), 5 (Untreated) are not used to rule out anti-K:", reason);
        Assert.Contains("weak (heterozygous) M expression", reason);
        Assert.Contains("Lab setting in Preferences", reason);
    }

    // ── Live Reactions headers ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheLiveHeaders_WithholdTheSameCells_AndSaySo()
    {
        using var iso = new IsolatedDatabase();
        SeedAntiM(iso);
        var run = iso.Db.GetPanelRuns(Accession, iso.Db.GetAllPanels().Single(p => p.Name == "Dosage panel").PanelId).Single();
        var ctx = new RunContext(run, iso.Db.GetPanelExtraAntigens(run.PanelId), iso.Db.GetPanelTypedAntigens(run.PanelId));
        var evidence = new LiveRuleoutRun(ctx, "Dosage panel", iso.Db.GetPanelCells(run.PanelId), iso.Db.GetReactions(run.RunId));
        var rules = new List<Rule>();

        var allowed = LiveRuleouts.Compute(new[] { evidence }, rules, 1);
        Assert.Contains("K", allowed.RuledOut);

        var withheld = LiveRuleouts.Compute(new[] { evidence }, rules, 1, new[] { "M" });
        Assert.DoesNotContain("K", withheld.RuledOut);
        Assert.Contains("Fya", withheld.RuledOut);
        var note = withheld.Describe("K");
        Assert.Contains("anti-K: no counting cells so far.", note);
        Assert.Contains("cell 4 (M+, anti-M called)", note);
    }

    [Fact]
    public void TheLiveHeaders_TakeTheCalledAntibodiesFromAnAnalysisThatStoresNothing()
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "ViewModels", "ReactionsViewModel.cs"));
        var body = src[src.IndexOf("private List<string> CalledDosingAntigens(")..];
        body = body[..body.IndexOf("private void SetLiveRuleouts(")];
        Assert.Contains("AppSettings.Current.CalledDosingCellsRuleOutOthers", body);
        Assert.Contains("AnalyzeSpecimen(accession, updateDb: false).CalledDosingAntibodies", body);
    }

    // ── Settings, record of the analysis, Preferences ────────────────────────────────────────────────────────────

    [Fact]
    public void TheSetting_IsPartOfTheAnalysisSettingsSnapshot_SoChangingItMarksAnalysesStale()
    {
        var before = new LabSettings().ClinicalSettingsJson();
        var after = new LabSettings { CalledDosingCellsRuleOutOthers = true }.ClinicalSettingsJson();
        Assert.Contains("\"CalledDosingCellsRuleOutOthers\":false", before);
        Assert.True(LabSettings.ClinicalSettingsDiffer(before, after));
        Assert.Contains(LabSettings.DescribeClinicalChanges(before, after),
            c => c == "CalledDosingCellsRuleOutOthers: False → True");
    }

    [Fact]
    public void AnOlderAnalysis_WithoutTheSetting_IsNotMarkedStaleByItsAddition()
    {
        using var doc = JsonDocument.Parse(new LabSettings().ClinicalSettingsJson());
        var older = JsonSerializer.Serialize(doc.RootElement.EnumerateObject()
            .Where(p => p.Name != "CalledDosingCellsRuleOutOthers")
            .ToDictionary(p => p.Name, p => p.Value));
        Assert.False(LabSettings.ClinicalSettingsDiffer(older, new LabSettings().ClinicalSettingsJson()));
    }

    [Fact]
    public void TheRuleTrace_RecordsTheSetting()
    {
        Assert.Equal("3", AnalysisRuleTrace.EngineVersion);
        var off = new LabSettings();
        var on = new LabSettings { CalledDosingCellsRuleOutOthers = true };
        Assert.Contains("\"CalledDosingCellsRuleOutOthers\":false", AnalysisRuleTrace.Serialize(new List<Rule>(), off));
        Assert.Contains("do not rule out other antibodies", AnalysisRuleTrace.Explain(new List<Rule>(), off));
        Assert.Contains("may rule out other antibodies", AnalysisRuleTrace.Explain(new List<Rule>(), on));
    }

    [Fact]
    public void AnalysisRecordsThePolicyItUsed()
    {
        Assert.Contains("do not rule out other antibodies", Analyze(cellsMayRuleOut: false).RuleConfigurationNote);
        Assert.Contains("may rule out other antibodies", Analyze(cellsMayRuleOut: true).RuleConfigurationNote);
    }

    [Fact]
    public void PreferencesExportAndImport_CarryTheSetting()
    {
        var json = PreferenceTransfer.Export(new LabSettings { CalledDosingCellsRuleOutOthers = true }, new DateTime(2026, 12, 12));
        Assert.Contains("\"calledDosingCellsRuleOutOthers\": true", json);
        var preview = PreferenceTransfer.Preview(json, new LabSettings());
        var change = Assert.Single(preview.Changes, c => c.Name == "calledDosingCellsRuleOutOthers");
        Assert.Equal("no", change.Before, ignoreCase: true);
        Assert.Equal("yes", change.After, ignoreCase: true);
    }

    [Fact]
    public void ThePreferencesDialog_LoadsAndSavesTheSetting()
    {
        var xaml = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Views", "Dialogs", "SettingsDialog.xaml"));
        Assert.Contains("x:Name=\"CalledDosingRuleOutCheck\"", xaml);
        var code = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Views", "Dialogs", "SettingsDialog.xaml.cs"));
        Assert.Contains("CalledDosingRuleOutCheck.IsChecked = s.CalledDosingCellsRuleOutOthers;", code);
        Assert.Contains("AppSettings.Current.CalledDosingCellsRuleOutOthers = CalledDosingRuleOutCheck.IsChecked == true;", code);
    }

    [Fact]
    public void TheAnalyzer_RepeatsUntilTheCalledSetSettles()
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Services", "AntibodyAnalyzer.cs"));
        var body = src[src.IndexOf("_calledDosing = new List<string>();")..];
        body = body[..body.IndexOf("var patterns = PatternMatching(")];
        Assert.Contains("for (var pass = 0; ; pass++)", body);
        Assert.Contains("if (grown.Count == _calledDosing.Count || pass >= 5) break;", body);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
