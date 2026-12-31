using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Validation.Study;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Round-2 identification accuracy: the multiple-antibody solver (smallest explaining set,
/// grade strength, phases), compound Rh antigens, the workup plan (low-incidence,
/// high-prevalence, 3 + 3 gap plan, cold reactivity removed by prewarm), the identification tier
/// and the study baseline gate.
/// </summary>
public class AntibodySolverTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "D", "C", "c", "E", "e", "f", "K", "k" };

    // ── Hand-built Rh panels ──────────────────────────────────────────────

    /// <summary>A cell from two Rh haplotypes (R1, R2, r), K-k+.</summary>
    private static PanelCell RhCell(string number, string h1, string h2)
    {
        var hap = new Dictionary<string, string[]>
        {
            ["R1"] = new[] { "D", "C", "e" },
            ["R2"] = new[] { "D", "c", "E" },
            ["r"] = new[] { "c", "e", "f" },
        };
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var ag in hap[h1].Concat(hap[h2])) cell.Antigens[ag] = "+";
        cell.Antigens["k"] = "+";
        return cell;
    }

    private static Reaction Rx(string cell, string ahg) => new()
    {
        RunId = 10, PanelId = PanelId, CellNumber = cell,
        IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext Context(List<PanelCell> cells, List<Reaction> reactions)
    {
        var run = new PanelRun { RunId = 10, PanelId = PanelId, SpecimenId = "HAND-BUILT" };
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: LabSettings.CreateDefault())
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

    private static AnalysisContext Score(AnalysisContext context)
    {
        AnalysisPipeline.Run(context, new IAnalysisStage[]
        {
            new AdsorptionPairingStage(), new RuleoutStage(), new CandidateScoringStage(),
            new ResidualAntibodyStage(), new MultipleAntibodySolverStage(),
        });
        return context;
    }

    /// <summary>
    /// Three R1R1 (nonreactive), two R2R2, three rr and two R1r cells. <paramref name="r2r2"/>,
    /// <paramref name="rr"/> and <paramref name="r1r"/> are their AHG grades.
    /// </summary>
    private static AnalysisContext RhPanel(string r2r2, string rr, string r1r)
    {
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1"),
            RhCell("4", "R2", "R2"), RhCell("5", "R2", "R2"),
            RhCell("6", "r", "r"), RhCell("7", "r", "r"), RhCell("8", "r", "r"),
            RhCell("9", "R1", "r"), RhCell("10", "R1", "r"),
        };
        var grades = new[] { "0", "0", "0", r2r2, r2r2, rr, rr, rr, r1r, r1r };
        return Context(cells, cells.Select((c, i) => Rx(c.CellNumber, grades[i])).ToList());
    }

    [Fact]
    public void Solver_SplitsAntiCAndAntiE_ByReactionStrength_AndRanksAntiFBelowThem()
    {
        // Anti-c 2+ (cc) / 1+ (Cc) with anti-E 3+: every E+ cell is also c+, so only the
        // stronger R2R2 cells show the anti-E.
        var context = Score(RhPanel(r2r2: "3+", rr: "2+", r1r: "1+"));

        var s = Assert.IsType<AntibodySetSolution>(context.AntibodySolution);
        Assert.True(s.Applied);
        Assert.Equal(new[] { "anti-E", "anti-c" }, s.Antibodies.OrderBy(a => a, StringComparer.Ordinal));
        Assert.True(s.ExplainsAll);
        Assert.NotEmpty(s.StrengthEvidence);
        Assert.Contains(s.StrengthEvidence, e => e.Contains("anti-E adds", StringComparison.Ordinal));
        Assert.True(context.Suspected.ContainsKey("anti-E"));
        Assert.True(context.Suspected["anti-f"] < context.Suspected["anti-E"]);
        Assert.True(context.Suspected["anti-f"] < context.Suspected["anti-c"]);
        Assert.NotNull(context.SuspectedStatistics["anti-f"].UnadjustedScore);
        Assert.Contains("not excluded", context.SuspectedStatistics["anti-f"].RankNote, StringComparison.Ordinal);
        Assert.False(context.RuledOut.ContainsKey("anti-f"));
    }

    [Fact]
    public void Solver_SingleAntiC_KeepsOneAntibody_AndRanksCompoundAntiFBelowIt()
    {
        // Anti-c alone: R2R2 and rr (cc) 2+, R1r (Cc) 1+. Anti-f fits every f+ cell but not R2R2.
        var context = Score(RhPanel(r2r2: "2+", rr: "2+", r1r: "1+"));

        var s = context.AntibodySolution!;
        Assert.Equal(new[] { "anti-c" }, s.Antibodies);
        Assert.Empty(s.StrengthEvidence);
        Assert.DoesNotContain("anti-E", context.Suspected.Keys);
        Assert.True(context.Suspected["anti-c"] > context.Suspected.GetValueOrDefault("anti-f"));
    }

    [Fact]
    public void CompoundAntigen_TrueAntiF_IsNotExplainedByAntiC()
    {
        // R2R2 (c+ f-) cells are nonreactive while every f+ cell reacts: anti-c does not explain it.
        var context = Score(RhPanel(r2r2: "0", rr: "2+", r1r: "2+"));

        Assert.False(CompoundRhAntigens.ComponentExplains(context, "f", "c"));
        Assert.Contains("anti-f", context.AntibodySolution!.Antibodies);
        Assert.True(context.Suspected["anti-f"] >= context.Suspected.GetValueOrDefault("anti-c"));
    }

    [Fact]
    public void CompoundAntigen_Table_CoversTheCisProductsAndG()
    {
        Assert.Equal(new[] { "c", "e" }, CompoundRhAntigens.Components["f"]);
        Assert.Equal(new[] { "C", "e" }, CompoundRhAntigens.Components["Ce"]);
        Assert.Equal(new[] { "D", "C" }, CompoundRhAntigens.Components["G"]);
        Assert.False(CompoundRhAntigens.IsCompound("c"));
    }

    [Fact]
    public void Solver_DoesNotRun_WhenNoCellReactsAboveTheReactiveAutocontrol()
    {
        var context = RhPanel(r2r2: "2+", rr: "2+", r1r: "2+");
        context.Reactions.Add(Rx("AC", "2+"));
        context.ByRun = InputAssemblyStage.GroupByRun(context.Reactions);
        Score(context);
        Assert.Null(context.AntibodySolution);
    }

    // ── Study scenarios through the real analyzer ─────────────────────────

    private static (AnalysisResult Result, IsolatedDatabase Iso) Analyze(string scenarioId, Action<IsolatedDatabase>? before = null)
    {
        var iso = new IsolatedDatabase();
        var scenario = StudyScenarios.All.Single(s => s.Id == scenarioId);
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        before?.Invoke(iso);
        return (iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario), updateDb: false), iso);
    }

    [Fact]
    public void Mixture_IsNotCalledPanreactive_WhenTheSolverExplainsIt()
    {
        var (r, iso) = Analyze("B2-14");
        using var _ = iso;
        Assert.True(r.AntibodySolution!.PanreactiveTagWithdrawn);
        Assert.DoesNotContain(r.ReactionPatterns, p => p.Kind is ReactionPatternClassifier.Panreactive or ReactionPatternClassifier.HighPrevalence);
        Assert.Contains(r.SpecialReactionNotes, n => n.StartsWith("Not called panreactive", StringComparison.Ordinal));
        Assert.True(r.Suspected["anti-f"] < r.Suspected["anti-E"]);
        Assert.Contains(r.Suggestions, s => s.StartsWith("Multiple-antibody solver", StringComparison.Ordinal));
    }

    [Fact]
    public void LowIncidence_SingleKpaCell_IsProbable_WithAntigenPositiveCellsRecommended()
    {
        var (r, iso) = Analyze("B1-22");
        using var _ = iso;
        var st = r.SuspectedStatistics["anti-Kpa"];
        Assert.False(st.MeetsIdentificationRule);
        Assert.Equal(IdentificationTier.Probable, st.Tier);
        Assert.Equal("Incomplete (probable)", st.IdentificationStatus);
        var workup = Assert.Single(r.WorkupRecommendations, w => w.Kind == WorkupRecommendation.LowIncidence);
        Assert.Equal("anti-Kpa", workup.Antibody);
        Assert.Contains(workup.Steps, s => s.Contains("Kpa+", StringComparison.Ordinal));
        var plan = Assert.Single(r.IdentificationGapPlans, p => p.Antibody == "anti-Kpa");
        Assert.Equal(2, plan.NeedPositive);
    }

    [Fact]
    public void GapPlan_NamesUntestedInventoryCells_AndSelectedCellVials()
    {
        // B1-08 (anti-K alone) now meets the default Either rule through Fisher, so a combination case is used.
        var (r, iso) = Analyze("B1-29", i => i.Db.AddSelectedCell(new SelectedCellVial
        {
            CellLabel = "K+k- donor 77",
            LotNumber = "SEL-1",
            ExpirationDate = DateTime.Today.AddDays(30).ToString("yyyy-MM-dd"),
            VialCount = 2,
            Antigens = new Dictionary<string, string>(StringComparer.Ordinal) { ["K"] = "++", ["k"] = "-" },
        }));
        using var _ = iso;
        var plan = Assert.Single(r.IdentificationGapPlans, p => p.Antibody == "anti-K");
        Assert.Equal(1, plan.NeedPositive);
        Assert.NotEmpty(plan.PositiveCells);
        Assert.Contains(plan.PositiveCells, c => c.StartsWith("selected cell K+k- donor 77", StringComparison.Ordinal)
                                                 || c.Contains("Study Panel", StringComparison.Ordinal));
        Assert.All(plan.PositiveCells, c => Assert.DoesNotContain("Study Panel A ", c, StringComparison.Ordinal));
        Assert.Matches(@"Test 1 more (homozygous )?K\+ cell", plan.Explanation);
        Assert.Contains(r.Suggestions, s => s.StartsWith("Cells still needed for the identification rule", StringComparison.Ordinal));
    }

    [Fact]
    public void HighPrevalence_PatientLubNegative_NamesAntiLub()
    {
        var (r, iso) = Analyze("B3-10");
        using var _ = iso;
        var workup = Assert.Single(r.WorkupRecommendations, w => w.Kind == WorkupRecommendation.HighPrevalence);
        Assert.Equal("anti-Lub", workup.Antibody);
        Assert.Contains(workup.Steps, s => s.Contains("DTT", StringComparison.Ordinal));
        Assert.Contains(workup.Steps, s => s.Contains("daratumumab", StringComparison.Ordinal));
        Assert.Equal(IdentificationTier.Probable, r.SuspectedStatistics["anti-Lub"].Tier);
        Assert.DoesNotContain("anti-k", r.Suspected.Keys);
    }

    [Fact]
    public void HighPrevalence_WithoutTyping_ListsTheHighIncidenceAntigensAsPossible()
    {
        var (r, iso) = Analyze("B1-09");
        using var _ = iso;
        var workup = Assert.Single(r.WorkupRecommendations, w => w.Kind == WorkupRecommendation.HighPrevalence);
        Assert.Null(workup.Antibody);
        Assert.Contains("k", workup.Antigens);
        Assert.Contains("Yta", workup.Antigens);
        Assert.Equal(IdentificationTier.Possible, r.SuspectedStatistics["anti-k"].Tier);
        Assert.False(r.SuspectedStatistics["anti-k"].MeetsIdentificationRule);
    }

    [Fact]
    public void Prewarm_ColdReactivityOnTheUntreatedRun_IsReported()
    {
        var (r, iso) = Analyze("B3-28");
        using var _ = iso;
        var cold = Assert.Single(r.ReactionPatterns, p => p.Kind == ReactionPatternClassifier.Cold);
        Assert.Contains("prewarmed run removes", cold.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void Tier_IsShownInTheGrid_AndNeverSaysConfirmed()
    {
        var (r, iso) = Analyze("B1-26");
        using var _ = iso;
        var rows = AnalysisRowMapper.SuspectedRows(r);
        Assert.All(rows, row => Assert.NotEqual("-", row.Tier));
        Assert.All(rows, row => Assert.DoesNotContain("Confirmed", row.Tier, StringComparison.Ordinal));
        var met = r.SuspectedStatistics.First(kv => kv.Value.MeetsIdentificationRule).Value;
        Assert.Equal("Meets rule, not confirmed", met.TierDisplay);
        Assert.StartsWith("Meets rule, not confirmed:", met.IdentificationDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Tier_StoredMeetsRuleWithoutTheRule_ShowsAsPossible()
    {
        var st = new SuspectedStatistics { Tier = IdentificationTier.MeetsRule, MeetsIdentificationRule = false };
        Assert.Equal(IdentificationTier.Possible, st.EffectiveTier);
        Assert.Equal("Incomplete", st.IdentificationStatus);
    }

    // ── Study baseline gate ───────────────────────────────────────────────

    private static StudyOutcome Outcome(string id, StudyVerdict v) => new()
    {
        Scenario = new StudyScenario(id, "t", "n", Array.Empty<string>(), Array.Empty<StudyAb>(), new[] { "A" }),
        Verdict = v,
    };

    [Fact]
    public void Baseline_FailsWhenACorrectCaseRegresses_OrTheCountDrops()
    {
        var baseline = StudyBaseline.Parse(new[] { "# comment", "", "X-1 Correct", "X-2 Partial", "X-3 Correct" });
        Assert.Equal(3, baseline.Count);

        Assert.Empty(StudyBaseline.Regressions(baseline, new[]
            { Outcome("X-1", StudyVerdict.Correct), Outcome("X-2", StudyVerdict.Correct), Outcome("X-3", StudyVerdict.Correct) }));

        var regressed = StudyBaseline.Regressions(baseline, new[]
            { Outcome("X-1", StudyVerdict.Correct), Outcome("X-2", StudyVerdict.Correct), Outcome("X-3", StudyVerdict.Partial) });
        Assert.Single(regressed);
        Assert.StartsWith("X-3", regressed[0], StringComparison.Ordinal);

        var dropped = StudyBaseline.Regressions(baseline, new[]
            { Outcome("X-1", StudyVerdict.Correct), Outcome("X-2", StudyVerdict.Miss), Outcome("X-3", StudyVerdict.Miss) });
        Assert.Contains(dropped, p => p.StartsWith("Correct scenarios dropped from 2", StringComparison.Ordinal));

        Assert.Throws<FormatException>(() => StudyBaseline.Parse(new[] { "X-1 Great" }));
    }

    [Fact]
    public void Baseline_File_ListsEveryStudyScenario()
    {
        var baseline = StudyBaseline.Parse(File.ReadAllLines(StudyBaseline.DefaultPath()));
        Assert.Equal(StudyScenarios.All.Select(s => s.Id).OrderBy(i => i, StringComparer.Ordinal),
            baseline.Keys.OrderBy(i => i, StringComparer.Ordinal));
    }
}
