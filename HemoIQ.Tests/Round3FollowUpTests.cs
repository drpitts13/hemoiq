using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 #28 (selected cells for doubtful rule-outs and masked antibodies), #29 (plain-language reasoning per
/// antibody) and the clinical-safety fix for antibodies that meet the rule only on cells another antibody explains
/// ("not separately demonstrated"). Small hand-built panels and results; no database.
/// </summary>
public class Round3FollowUpTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "K", "k", "E", "e", "c", "Jka", "Jkb" };

    private static PanelCell Cell(string number, params (string Antigen, string Value)[] antigens)
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var (antigen, value) in antigens) cell.Antigens[antigen] = value;
        return cell;
    }

    private static Reaction Rx(string cell, string ahg) => new()
    {
        RunId = 10, PanelId = PanelId, CellNumber = cell,
        IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext Context(List<PanelCell> cells, List<Reaction> reactions, LabSettings settings)
    {
        var run = new PanelRun { RunId = 10, PanelId = PanelId, SpecimenId = "HAND-BUILT" };
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: settings)
        {
            Reactions = reactions,
            Runs = new List<PanelRun> { run },
            Contexts = new Dictionary<int, RunContext> { [10] = new RunContext(run, typedAntigens: Typed) },
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        return context;
    }

    private static LabSettings Rule(int n, string mode = LabSettings.RuleModeCells)
    {
        var s = LabSettings.CreateDefault();
        s.IdentificationCellCount = n;
        s.IdentificationRuleMode = mode;
        return s;
    }

    // ── Not separately demonstrated (clinical safety) ─────────────────────

    /// <summary>
    /// Anti-E only. Every reactive K+ cell (1-3) is also E+; E reacts on its own (cell 4, E+ K-); the one K+ cell
    /// without E (5, K+k+, so not a rule-out) did not react. Cells 6-8 are E- K- and nonreactive.
    /// </summary>
    private static AnalysisContext PassengerK(LabSettings settings, bool withOwnKCell = true, bool solved = true)
    {
        var cells = new List<PanelCell>
        {
            Cell("1", ("E", "+"), ("K", "+"), ("k", "+")),
            Cell("2", ("E", "+"), ("e", "+"), ("K", "+"), ("k", "+")),
            Cell("3", ("E", "+"), ("e", "+"), ("K", "+"), ("k", "+")),
            Cell("4", ("E", "+"), ("e", "+"), ("k", "+")),
            Cell("6", ("e", "+"), ("k", "+")),
            Cell("7", ("e", "+"), ("k", "+")),
            Cell("8", ("e", "+"), ("k", "+")),
        };
        var reactions = new List<Reaction> { Rx("1", "2+"), Rx("2", "2+"), Rx("3", "2+"), Rx("4", "2+"), Rx("6", "0"), Rx("7", "0"), Rx("8", "0") };
        if (withOwnKCell)
        {
            cells.Add(Cell("5", ("e", "+"), ("K", "+"), ("k", "+")));
            reactions.Add(Rx("5", "0"));
        }
        var context = Context(cells, reactions, settings);
        int n = AnalysisRules.IdentificationCellCount(settings);
        context.SuspectedStatistics["anti-E"] = new SuspectedStatistics { PositiveAgPositiveCount = 4, NegativeAgNegativeCount = withOwnKCell ? 4 : 3, IdentificationRequired = n };
        context.SuspectedStatistics["anti-K"] = new SuspectedStatistics { PositiveAgPositiveCount = 3, NegativeAgNegativeCount = 3, IdentificationRequired = n };
        if (solved)
            context.AntibodySolution = new AntibodySetSolution { Antibodies = { "anti-E" }, Applied = true };
        return context;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void PassengerWhoseOwnCellsDidNotReact_IsNotSeparatelyDemonstrated(int n)
    {
        var context = PassengerK(Rule(n));
        new IdentificationRuleStage().Execute(context);

        var k = context.SuspectedStatistics["anti-K"];
        Assert.False(k.MeetsIdentificationRule);
        Assert.Equal(new[] { "anti-E" }, k.NotSeparatelyDemonstratedBy);
        Assert.Equal(1, k.NotSeparatelyDemonstratedCells);
        Assert.Equal("Not separately demonstrated", k.IdentificationStatus);
        Assert.Contains("not separately demonstrated", k.NotMetReason, StringComparison.Ordinal);
        Assert.Contains("not ruled out", k.NotMetReason, StringComparison.Ordinal);
        // The cells still needed are K+ cells without E, for the lab's own N + N.
        Assert.Contains("K+ cell(s), E-", k.CellsStillNeeded, StringComparison.Ordinal);
        Assert.Contains($"the lab's {n} + {n} rule", k.CellsStillNeeded, StringComparison.Ordinal);
        Assert.DoesNotContain("3 + 3", n == 1 ? k.CellsStillNeeded : "", StringComparison.Ordinal);
        // The explaining antibody keeps the rule, and nothing is ruled out.
        Assert.True(context.SuspectedStatistics["anti-E"].MeetsIdentificationRule);
        Assert.Empty(context.SuspectedStatistics["anti-E"].NotSeparatelyDemonstratedBy);
        Assert.Empty(context.RuledOut);
    }

    [Fact]
    public void WithoutASolvedSet_TheOtherSuspectsMeetingTheCountsExplain()
    {
        var context = PassengerK(Rule(3), solved: false);
        new IdentificationRuleStage().Execute(context);
        Assert.Equal(new[] { "anti-E" }, context.SuspectedStatistics["anti-K"].NotSeparatelyDemonstratedBy);
    }

    [Fact]
    public void WithNoOwnCellTested_ItStillMeetsTheRule_TheMaskingCheckDecides()
    {
        // With no K+ E- cell at all, nothing argues against anti-K: it is left as before.
        var context = PassengerK(Rule(3), withOwnKCell: false);
        new IdentificationRuleStage().Execute(context);
        var k = context.SuspectedStatistics["anti-K"];
        Assert.True(k.MeetsIdentificationRule);
        Assert.Empty(k.NotSeparatelyDemonstratedBy);
    }

    [Fact]
    public void OwnReactiveCell_KeepsTheRule()
    {
        // The K+ E- cell reacts: anti-K is shown on a cell of its own.
        var context = PassengerK(Rule(3));
        context.Reactions.Single(r => r.CellNumber == "5").AHG = "2+";
        context.Reactions.Single(r => r.CellNumber == "5").CC = "NT";
        context.ByRun = InputAssemblyStage.GroupByRun(context.Reactions);
        new IdentificationRuleStage().Execute(context);
        Assert.True(context.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
        Assert.Empty(context.SuspectedStatistics["anti-K"].NotSeparatelyDemonstratedBy);
    }

    [Fact]
    public void OldResultsWithoutTheField_ReadBack()
    {
        var st = System.Text.Json.JsonSerializer.Deserialize<SuspectedStatistics>("{\"MeetsIdentificationRule\":false,\"IdentificationRequired\":3}")!;
        Assert.Empty(st.NotSeparatelyDemonstratedBy);
        Assert.Equal("Incomplete", st.IdentificationStatus);
        Assert.Equal(string.Empty, st.NotMetReason);
    }

    // ── #28 selected cells for doubtful rule-outs and masked antibodies ───

    private static AnalysisResult DoubtfulJka(bool reconsidered = false) => new()
    {
        RuledOut = { ["anti-Jka"] = 1 },
        Suspected = reconsidered ? new Dictionary<string, double> { ["anti-Jka"] = 0.3, ["anti-E"] = 0.9 } : new Dictionary<string, double> { ["anti-E"] = 0.9 },
        SuspectedStatistics = { ["anti-E"] = new SuspectedStatistics { PositiveAgPositiveCount = 3, NegativeAgNegativeCount = 3, IdentificationRequired = 3, MeetsIdentificationRule = true } },
        RuleoutStrengths = { ["anti-Jka"] = RuleoutStrength.ProbablyExcluded },
        RuleoutEvaluations =
        {
            new RuleoutEvaluation
            {
                Antibody = "anti-Jka", Antigen = "Jka", ObservedCount = 1, RequiredCount = 1, MeetsCriteria = true,
                Strength = RuleoutStrength.ProbablyExcluded,
                Cells = { new RuleoutDetail { PanelName = "P", CellNumber = "4", Antigen = "Jka", IsHomozygous = false, DonorKey = "P/4" } },
            },
        },
        ReconsideredRuleouts = reconsidered
            ? new List<ReconsideredRuleout> { new() { Antibody = "anti-Jka", Antigen = "Jka", LikelihoodRatio = 150, ExplainedBy = "anti-E", Strength = RuleoutStrength.ProbablyExcluded } }
            : new List<ReconsideredRuleout>(),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DoubtfulRuleout_GetsAHomozygousCell_ThatWouldConfirmOrOverturnIt(bool reconsidered)
    {
        var stock = new Panel { PanelId = 5, Name = "Selected cells", LotNumber = "S5" };
        var inventory = new (Panel, PanelCell)[]
        {
            (stock, Cell("1", ("Jka", "+"), ("Jkb", "-"), ("e", "+"))),   // homozygous Jka, E-
            (stock, Cell("2", ("Jka", "+"), ("Jkb", "+"), ("e", "+"))),   // heterozygous: would not settle it
            (stock, Cell("3", ("Jka", "+"), ("Jkb", "-"), ("E", "+"))),   // homozygous but E+: would react for anti-E
        };
        var result = DoubtfulJka(reconsidered);
        var doubtful = Assert.Single(SelectedCellRecommender.DoubtfulRuleouts(result));
        Assert.Equal(reconsidered, doubtful.Reconsidered);
        Assert.Contains("heterozygous", doubtful.Why, StringComparison.Ordinal);

        var recs = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(), inventory);
        var best = recs.First(r => r.TestsDoubtfulRuleout);
        Assert.Equal("1", best.CellNumber);
        Assert.Contains("homozygous Jka+ Jkb-", best.Explanation, StringComparison.Ordinal);
        Assert.Contains("confirm the rule-out of anti-Jka", best.Explanation, StringComparison.Ordinal);
        Assert.Contains("overturn", best.Explanation, StringComparison.Ordinal);
        Assert.Contains("enzyme-treated", best.Explanation, StringComparison.Ordinal); // Kidd is enzyme-enhanced
        Assert.DoesNotContain(recs, r => r.CellNumber != "1" && r.TestsDoubtfulRuleout);
    }

    [Fact]
    public void FirmRuleout_IsNotFollowedUp()
    {
        var result = DoubtfulJka();
        result.RuleoutStrengths["anti-Jka"] = RuleoutStrength.Excluded;
        Assert.Empty(SelectedCellRecommender.DoubtfulRuleouts(result));
    }

    [Fact]
    public void MaskedAntibody_GetsACellWithoutTheMaskingAntigen()
    {
        var stock = new Panel { PanelId = 6, Name = "Selected cells", LotNumber = "S6" };
        var inventory = new (Panel, PanelCell)[]
        {
            (stock, Cell("1", ("E", "+"), ("c", "-"), ("e", "+"))),
            (stock, Cell("2", ("E", "+"), ("c", "+"), ("e", "+"))),
        };
        var result = new AnalysisResult
        {
            Suspected = { ["anti-c"] = 0.95, ["anti-E"] = 0.6 },
            SuspectedStatistics =
            {
                ["anti-c"] = new SuspectedStatistics { PositiveAgPositiveCount = 4, NegativeAgNegativeCount = 3, IdentificationRequired = 3, MeetsIdentificationRule = true },
                ["anti-E"] = new SuspectedStatistics { PositiveAgPositiveCount = 3, NegativeAgNegativeCount = 3, IdentificationRequired = 3, MaskedBy = { "anti-c" }, AvoidAntigens = { "c" } },
            },
            AntibodySolution = new AntibodySetSolution { Antibodies = { "anti-c" }, Masked = { ["anti-E"] = "strength" }, Applied = true },
        };
        var hidden = Assert.Single(SelectedCellRecommender.HiddenAntibodies(result));
        Assert.Equal("anti-E", hidden.Antibody);

        var recs = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(), inventory);
        var best = recs.Single(r => r.SeparatesHiddenAntibody);
        Assert.Equal("1", best.CellNumber);
        Assert.Contains("E+ c-", best.Explanation, StringComparison.Ordinal);
        Assert.Contains("apart from anti-c", best.Explanation, StringComparison.Ordinal);
        Assert.Contains("possibly masked", best.Explanation, StringComparison.Ordinal);
    }

    // ── #29 plain-language reasoning ──────────────────────────────────────

    [Fact]
    public void Reasoning_RuledOutOnAHeterozygousCell_WithDosageAndLikelihood()
    {
        var result = DoubtfulJka();
        result.SettingsUsed = Rule(3);
        result.DosageAssessments = new List<DosageAssessment> { new() { Antibody = "anti-Jka", Antigen = "Jka", Signature = true } };
        result.EvidenceLikelihoods = new Dictionary<string, CandidateLikelihood> { ["anti-Jka"] = new() { Antibody = "anti-Jka", LikelihoodRatio = 14 } };

        var line = AntibodyReasoning.Line("anti-Jka", result);

        Assert.Equal("anti-Jka: ruled out on 1 heterozygous cell (probably excluded); dosage pattern present; " +
                     "evidence favours anti-Jka 14.0:1; next: retest with a homozygous Jka+ Jkb- cell (or an enzyme-treated cell, which enhances it).", line);
    }

    [Theory]
    [InlineData(1, LabSettings.RuleModeCells, false, "the lab's 1+1 rule")]
    [InlineData(3, LabSettings.RuleModeCells, false, "the lab's 3+3 rule")]
    [InlineData(2, LabSettings.RuleModeEither, false, "the lab's 2+2 rule or Fisher p ≤ 0.05")]
    [InlineData(3, LabSettings.RuleModeFisher, false, "the lab's Fisher p ≤ 0.05 rule")]
    [InlineData(1, LabSettings.RuleModeCells, true, "this analysis's 1+1 rule")]
    public void Reasoning_NamesTheRuleTheAnalysisUsed(int n, string mode, bool overridden, string expected)
    {
        var result = new AnalysisResult { SettingsUsed = Rule(n, mode), IdentificationRuleOverridden = overridden };
        Assert.Equal(expected, AntibodyReasoning.RuleName(result, null));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Reasoning_SuspectedShortOfTheRule_SaysWhatIsNeeded(int n)
    {
        var result = new AnalysisResult
        {
            SettingsUsed = Rule(n),
            Suspected = { ["anti-K"] = 0.7 },
            SuspectedStatistics =
            {
                ["anti-K"] = new SuspectedStatistics
                {
                    IdentificationRequired = n, PositiveAgPositiveCount = n - 1, NegativeAgNegativeCount = n,
                    NeedPositiveCells = 1, AvoidAntigens = { "E" },
                },
            },
            EvidenceLikelihoods = new Dictionary<string, CandidateLikelihood> { ["anti-K"] = new() { LikelihoodRatio = 0.1 } },
        };
        var line = AntibodyReasoning.Line("anti-K", result);
        Assert.StartsWith("anti-K: short of the lab's " + $"{n}+{n} rule", line);
        Assert.Contains($"needs 1 more reactive K+ E- cell(s) for the lab's {n}+{n} rule", line);
        Assert.Contains("evidence is against anti-K 10.0:1", line);
        if (n == 1) Assert.DoesNotContain("3+3", line);
    }

    [Fact]
    public void Reasoning_ShowsInTheTooltipExplainRowAndReport()
    {
        var result = DoubtfulJka();
        result.SettingsUsed = Rule(3);
        result.CandidateExplanations = AnalysisExplainer.Build(result);
        var exp = result.CandidateExplanations.Single(e => e.Antibody == "anti-Jka");
        Assert.StartsWith("anti-Jka: ruled out on 1 heterozygous cell", exp.Reasoning);

        Assert.StartsWith("anti-Jka: ruled out", WhyTooltip.ForAntibody(result, "anti-Jka"));
        var row = AnalysisRowMapper.ExplanationRows(result).Single(r => r.Antibody == "anti-Jka");
        Assert.Equal(exp.Reasoning, row.Reasoning);
        Assert.StartsWith(exp.Reasoning, row.Narrative);
        Assert.Contains("In short: " + exp.Reasoning, AnalysisExplainer.FormatDocument(result));
        // A result saved before #29 has no reasoning: the tooltip is the narrative alone.
        exp.Reasoning = string.Empty;
        Assert.Equal(WhyTooltip.Wrap(exp.Narrative), WhyTooltip.ForAntibody(result, "anti-Jka"));
    }

    [Fact]
    public void CombinationRows_CarryTheSeparationNote()
    {
        var result = new AnalysisResult
        {
            Combinations = { new AntibodyCombination { Antibodies = { "anti-D", "anti-C" }, Probabilities = { 0.9, 0.8 }, SeparationNote = "Test D- C+ cells." } },
        };
        var row = Assert.Single(AnalysisRowMapper.CombinationRows(result));
        Assert.Equal("Test D- C+ cells.", row.SeparationNote);
        Assert.Equal("Test D- C+ cells.", row.SeparationToolTip);
        Assert.Null(new CombinationRow().SeparationToolTip);
    }
}

/// <summary>Round 3 leftover gaps (b) and (c): the rule-override panel's lock after Confirm ID, and the sandbox applying the override.</summary>
public class Round3RuleOverrideGapTests
{
    /// <summary>E+ on cells 1 and 2 (reactive), E- on 3 and 4 (nonreactive): anti-E meets 1 + 1 or 2 + 2, not 3 + 3.</summary>
    private static void Seed(HemoIQ.Tests.Infrastructure.IsolatedDatabase iso, string accession)
    {
        iso.Db.AddSpecimen(accession, "serum", null);
        var panelId = iso.Db.AddPanel("Gap panel " + accession, "G1", "V", 4, null, false);
        iso.Db.LinkSpecimenPanel(accession, panelId);
        foreach (var (cell, value) in iso.Db.GetPanelCells(panelId).Zip(new[] { "+", "+", "-", "-" }))
        {
            iso.Db.UpdatePanelCellAntigen(cell.Id, "E", value);
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", "+");
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", "-");
        }
        iso.Db.SaveReaction(accession, panelId, "1", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "2", "0", "0", "3+", "NT");
        iso.Db.SaveReaction(accession, panelId, "3", "0", "0", "0", "2+");
        iso.Db.SaveReaction(accession, panelId, "4", "0", "0", "0", "2+");
    }

    private static LabSettings Lab(int n)
    {
        var s = LabSettings.CreateDefault();
        s.IdentificationCellCount = n;
        s.IdentificationRuleMode = LabSettings.RuleModeCells;
        return s;
    }

    [Fact]
    public void RuleOverridePanel_LocksAfterConfirmId_OnTheSameScreen_AndUnlocksAfterClear()
    {
        using var iso = new HemoIQ.Tests.Infrastructure.IsolatedDatabase();
        Seed(iso, "GAP-B");
        iso.Analyzer.AnalyzeSpecimen("GAP-B");
        var shown = iso.Db.GetSpecimen("GAP-B")!; // the screen keeps this object; it is not re-read on Confirm ID
        var vm = new RuleOverrideViewModel(iso.Db, () => shown, iso.Session, () => { });
        vm.Load(shown);
        Assert.False(vm.IsLocked);
        Assert.True(vm.CanEdit);

        iso.Db.SetSpecimenFinalCall("GAP-B", "anti-E", null, "TE");
        Assert.False(shown.HasFinalCall); // stale copy
        vm.RefreshLockState();
        Assert.True(vm.IsLocked);
        Assert.False(vm.CanEdit);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        // Load with the stale object reads the stored record too.
        vm.Load(shown);
        Assert.True(vm.IsLocked);

        iso.Db.ClearSpecimenFinalCall("GAP-B", "Amend");
        vm.RefreshLockState();
        Assert.False(vm.IsLocked);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void RuleSandbox_AppliesTheSpecimensOverride_LikeTheAnalyzer(int n, bool meets)
    {
        using var iso = new HemoIQ.Tests.Infrastructure.IsolatedDatabase();
        Seed(iso, "GAP-C");
        var lab = Lab(3);
        Assert.False(RuleSandbox.Analyze(iso.Db, "GAP-C", null, lab).SuspectedStatistics["anti-E"].MeetsIdentificationRule);

        iso.Db.SetIdentificationRuleOverride("GAP-C", n, null, "Limited cells");
        var sandbox = RuleSandbox.Analyze(iso.Db, "GAP-C", null, lab);
        var analyzer = iso.Analyzer.AnalyzeSpecimen("GAP-C", updateDb: false, lab);
        Assert.Equal(meets, sandbox.SuspectedStatistics["anti-E"].MeetsIdentificationRule);
        Assert.Equal(analyzer.SuspectedStatistics["anti-E"].MeetsIdentificationRule, sandbox.SuspectedStatistics["anti-E"].MeetsIdentificationRule);
        Assert.True(sandbox.IdentificationRuleOverridden);
        Assert.Equal(analyzer.IdentificationRuleUsed, sandbox.IdentificationRuleUsed);
        Assert.Equal(n, sandbox.SettingsUsed!.IdentificationCellCount);
        Assert.Equal(3, lab.IdentificationCellCount); // the lab settings passed in are untouched
    }
}
