using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 #10-#17: combinations and masked antibodies. The global solver is the combination path
/// (alternatives, second-pass seeds), masked antibodies found by reaction strength, the additive
/// strength model, ruled-out antibodies at a penalty, the reactive-autocontrol baseline, linked
/// passengers, the common combinations and the combination-aware identification rule (for the lab's
/// N of 1 and 3, every rule method) with the cells still needed fed to the selected-cell recommender.
/// </summary>
public class CombinationSolverTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "D", "C", "c", "E", "e", "f", "K", "k" };

    /// <summary>A cell from two Rh haplotypes (R1, R2, r), K-k+ unless <paramref name="kell"/>.</summary>
    private static PanelCell RhCell(string number, string h1, string h2, bool kell = false)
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
        // f is made in cis by c and e on the r haplotype only.
        cell.Antigens["f"] = h1 == "r" || h2 == "r" ? "+" : "-";
        cell.Antigens["k"] = "+";
        if (kell) cell.Antigens["K"] = "+";
        return cell;
    }

    private static Reaction Rx(string cell, string ahg) => new()
    {
        RunId = 10, PanelId = PanelId, CellNumber = cell,
        IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext Context(List<PanelCell> cells, List<Reaction> reactions, LabSettings? settings = null)
    {
        var run = new PanelRun { RunId = 10, PanelId = PanelId, SpecimenId = "HAND-BUILT" };
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: settings ?? LabSettings.CreateDefault())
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

    private static AnalysisContext Score(AnalysisContext context, Action<AnalysisContext>? beforeSolver = null)
    {
        AnalysisPipeline.Run(context, new IAnalysisStage[]
        {
            new AdsorptionPairingStage(), new RuleoutStage(), new CandidateScoringStage(), new ResidualAntibodyStage(),
        });
        beforeSolver?.Invoke(context);
        AnalysisPipeline.Run(context, new IAnalysisStage[] { new MultipleAntibodySolverStage(), new IdentificationRuleStage() });
        return context;
    }

    private static LabSettings Settings(int n = 3, string mode = LabSettings.RuleModeEither, int boost = 0)
    {
        var s = LabSettings.CreateDefault();
        s.IdentificationCellCount = n;
        s.IdentificationRuleMode = mode;
        s.SolverCombinationBoostGrades = boost;
        return s;
    }

    /// <summary>
    /// Anti-c 2+ (any c+ cell) with a weaker-looking hidden antibody: three R1R1 cells (nonreactive),
    /// one R2R2 cell at <paramref name="r2r2"/>, three rr cells 2+, two R1r 2+ and one R2r 2+.
    /// Every E+ cell is c+, so only the R2R2 grade can point to anti-E.
    /// </summary>
    private static AnalysisContext MaskedPanel(string r2r2, LabSettings? settings = null)
    {
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1"),
            RhCell("4", "R2", "R2"),
            RhCell("5", "r", "r"), RhCell("6", "r", "r"), RhCell("7", "r", "r"),
            RhCell("8", "R1", "r"), RhCell("9", "R1", "r"), RhCell("10", "R2", "r"),
        };
        var grades = new[] { "0", "0", "0", r2r2, "2+", "2+", "2+", "2+", "2+", "2+" };
        return Context(cells, cells.Select((c, i) => Rx(c.CellNumber, grades[i])).ToList(), settings);
    }

    // ── #10 strength-based unmasking ──────────────────────────────────────

    [Fact]
    public void Masked_AntiE_UnderAntiC_IsSuspectedBelowTheSet_AndNeverMeetsTheRule()
    {
        var context = Score(MaskedPanel(r2r2: "3+"));

        var s = context.AntibodySolution!;
        Assert.Equal(new[] { "anti-c" }, s.Antibodies);
        Assert.True(s.Masked.ContainsKey("anti-E"), s.Explanation);
        Assert.Contains("may be masked", s.Masked["anti-E"], StringComparison.Ordinal);
        Assert.Contains("cell 4", s.Masked["anti-E"], StringComparison.Ordinal);
        Assert.True(context.Suspected["anti-E"] < context.Suspected["anti-c"]);
        var e = context.SuspectedStatistics["anti-E"];
        Assert.Equal(new[] { "anti-c" }, e.MaskedBy);
        Assert.False(e.MeetsIdentificationRule);
        Assert.Contains("c-", e.CellsStillNeeded, StringComparison.Ordinal);
        Assert.False(context.RuledOut.ContainsKey("anti-E") && context.Suspected.ContainsKey("anti-E") && e.MeetsIdentificationRule);
    }

    [Fact]
    public void NoStrengthExcess_NothingIsMasked()
    {
        var context = Score(MaskedPanel(r2r2: "2+"));
        Assert.Empty(context.AntibodySolution!.Masked);
        Assert.False(context.SuspectedStatistics.TryGetValue("anti-E", out var e) && e.MaskedBy.Count > 0);
    }

    [Fact]
    public void Unmasking_CanBeSwitchedOff()
    {
        var settings = Settings();
        settings.SolverStrengthUnmasking = false;
        var context = Score(MaskedPanel(r2r2: "3+", settings));
        Assert.Empty(context.AntibodySolution!.Masked);
    }

    // ── #11 additive strength model ───────────────────────────────────────

    /// <summary>Anti-c 2+ and anti-K 2+; the one K+ c+ cell reacts 3+ (the two add up).</summary>
    private static AnalysisContext AdditivePanel(int boost)
    {
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1", kell: true),
            RhCell("4", "R1", "R1", kell: true), RhCell("5", "r", "r"), RhCell("6", "r", "r"),
            RhCell("7", "r", "r", kell: true), RhCell("8", "R1", "R1"),
        };
        var grades = new[] { "0", "0", "2+", "2+", "2+", "2+", "3+", "0" };
        return Context(cells, cells.Select((c, i) => Rx(c.CellNumber, grades[i])).ToList(), Settings(boost: boost));
    }

    [Fact]
    public void AdditiveModel_ACellWithBothAntigens_MayReactMoreStrongly()
    {
        var max = Score(AdditivePanel(boost: 0)).AntibodySolution!;
        var additive = Score(AdditivePanel(boost: 1)).AntibodySolution!;

        Assert.Equal(new[] { "anti-K", "anti-c" }, max.Antibodies.OrderBy(a => a, StringComparer.Ordinal));
        Assert.Equal(new[] { "anti-K", "anti-c" }, additive.Antibodies.OrderBy(a => a, StringComparer.Ordinal));
        Assert.Equal(1, additive.CombinationBoostGrades);
        Assert.True(additive.Cost < max.Cost, $"{additive.Cost} vs {max.Cost}");
    }

    [Fact]
    public void BoostSetting_IsClampedAndRecordedWhenChanged()
    {
        var s = LabSettings.CreateDefault();
        Assert.Equal(0, s.SolverCombinationBoostGrades);
        Assert.DoesNotContain("SolverCombinationBoostGrades", s.ClinicalSettingsJson(), StringComparison.Ordinal);
        s.SolverCombinationBoostGrades = 7;
        s.Clamp();
        Assert.Equal(2, s.SolverCombinationBoostGrades);
        Assert.Contains("SolverCombinationBoostGrades", s.ClinicalSettingsJson(), StringComparison.Ordinal);
        Assert.Equal(2, s.Clone().SolverCombinationBoostGrades);
    }

    // ── #12 global search: alternatives and second-pass seeds ─────────────

    [Fact]
    public void Alternatives_AreAtMostThree_WithTheirCosts()
    {
        var s = Score(MaskedPanel(r2r2: "3+")).AntibodySolution!;
        Assert.InRange(s.Alternatives.Count, 0, MultipleAntibodySolverStage.MaxAlternatives);
        Assert.Equal(s.Alternatives.Count, s.AlternativeCosts.Count);
        Assert.All(s.AlternativeCosts, c => Assert.InRange(c, s.Cost - 1e-6, s.Cost + MultipleAntibodySolverStage.AlternativeTolerance + 1e-6));
    }

    [Fact]
    public void ResidualFindings_AreAppliedOnlyThroughTheSolver()
    {
        var context = Score(AdditivePanel(boost: 0));
        foreach (var f in context.ResidualFindings)
        {
            var inASet = context.AntibodySolution!.Antibodies.Contains(f.Antibody)
                         || context.AntibodySolution.Alternatives.Any(a => a.Contains(f.Antibody));
            Assert.Equal(inASet, f.Applied);
            Assert.Equal(f.Applied, f.SolverNote.Length == 0);
            if (f.Applied) Assert.True(context.Suspected.ContainsKey(f.Antibody));
        }
    }

    // ── #13 ruled-out antibodies at a penalty ─────────────────────────────

    /// <summary>Anti-K 3+: four K+ cells react, six K- cells do not (all R1R1, so no Rh antibody fits).</summary>
    private static AnalysisContext KellPanel(LabSettings? settings = null)
    {
        var cells = Enumerable.Range(1, 10).Select(i => RhCell(i.ToString(), "R1", "R1", kell: i <= 4)).ToList();
        return Context(cells, cells.Select(c => Rx(c.CellNumber, c.Antigens["K"] == "+" ? "3+" : "0")).ToList(), settings);
    }

    /// <summary>Marks anti-K as ruled out (as a false-negative rule-out would) before the solver runs.</summary>
    private static void RuleOutAntiK(AnalysisContext context, RuleoutStrength strength)
    {
        context.RuledOut["anti-K"] = 1;
        context.RuleoutStrengths["anti-K"] = strength;
        context.Suspected.Remove("anti-K");
        context.SuspectedStatistics.Remove("anti-K");
        context.ResidualFindings.Clear();
    }

    [Fact]
    public void ProbablyExcludedAntibody_MayJoinTheBestSet_ButIsNotAddedBack()
    {
        var context = Score(KellPanel(), c => RuleOutAntiK(c, RuleoutStrength.ProbablyExcluded));

        var s = context.AntibodySolution!;
        Assert.Contains("anti-K", s.Antibodies);
        Assert.Contains("anti-K", s.RuledOutMembers);
        Assert.DoesNotContain("anti-K", context.Suspected.Keys);
        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        Assert.Contains("ruled out", s.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void ExcludedAntibody_IsBarred_AndTheSettingTurnsTheRuledOutPoolOff()
    {
        var excluded = Score(KellPanel(), c => RuleOutAntiK(c, RuleoutStrength.Excluded));
        Assert.DoesNotContain("anti-K", excluded.AntibodySolution?.Antibodies ?? new List<string>());

        var settings = Settings();
        settings.SolverConsidersRuledOut = false;
        var off = Score(KellPanel(settings), c => RuleOutAntiK(c, RuleoutStrength.ProbablyExcluded));
        Assert.DoesNotContain("anti-K", off.AntibodySolution?.Antibodies ?? new List<string>());
    }

    // ── #14 reactive autocontrol ──────────────────────────────────────────

    [Fact]
    public void ReactiveAutocontrol_TheSolverModelsTheReactionsAboveIt()
    {
        // A warm autoantibody 1+ on every cell and the autocontrol, with anti-c 3+ on c+ cells.
        var context = MaskedPanel(r2r2: "3+");
        foreach (var r in context.Reactions) r.AHG = r.AHG == "0" ? "1+" : "3+";
        context.Reactions.Add(Rx("AC", "1+"));
        context.ByRun = InputAssemblyStage.GroupByRun(context.Reactions);
        Score(context);

        var s = Assert.IsType<AntibodySetSolution>(context.AntibodySolution);
        Assert.Contains("autocontrol", s.AutocontrolHandling, StringComparison.Ordinal);
        Assert.Contains("anti-c", s.Antibodies);
        Assert.True(context.Suspected.ContainsKey("anti-c"));
        var c = context.SuspectedStatistics["anti-c"];
        // Every cell reacts as entered, so no antigen-negative cell is nonreactive: the rule cannot be met.
        Assert.Equal(0, c.NegativeAgNegativeCount);
        Assert.False(c.MeetsIdentificationRule);
        Assert.Contains("adsorbed aliquot", s.Explanation, StringComparison.Ordinal);
    }

    // ── #15 linked passengers ─────────────────────────────────────────────

    [Fact]
    public void HaplotypeLinkage_Table()
    {
        Assert.True(HaplotypeLinkage.Linked("C", "D"));
        Assert.True(HaplotypeLinkage.Linked("E", "c"));
        Assert.True(HaplotypeLinkage.Linked("S", "M"));
        Assert.True(HaplotypeLinkage.Linked("f", "e"));
        Assert.True(HaplotypeLinkage.Linked("P1", "K"));
        Assert.False(HaplotypeLinkage.Linked("K", "D"));
        Assert.False(HaplotypeLinkage.Linked("c", "C")); // antithetical, not linked; and case matters
        Assert.Contains("R1", HaplotypeLinkage.Describe("C", "D"), StringComparison.Ordinal);
    }

    [Fact]
    public void LinkedPassenger_IsRankedBelowTheSet_WithAnExplainedByNote()
    {
        var context = Score(MaskedPanel(r2r2: "2+"));
        Assert.True(context.Suspected.TryGetValue("anti-f", out var f));
        Assert.True(f < context.Suspected["anti-c"]);
        var st = context.SuspectedStatistics["anti-f"];
        Assert.Contains("anti-c", st.ExplainedBy);
        Assert.Contains("anti-c", st.LinkedTo);
        Assert.Contains("explained by anti-c", context.AntibodySolution!.Demoted["anti-f"], StringComparison.Ordinal);
        Assert.Contains("r (ce)", context.AntibodySolution.Demoted["anti-f"], StringComparison.Ordinal);
    }

    // ── #16 common combinations ───────────────────────────────────────────

    [Fact]
    public void CommonCombinations_HaveSeparationNotes_InEitherOrder()
    {
        foreach (var (a, b) in MultipleAntibodySolverStage.CommonCombinations)
        {
            Assert.NotNull(AntibodyCombinationStage.SeparationNoteFor(a, b));
            Assert.NotNull(AntibodyCombinationStage.SeparationNoteFor(b, a));
        }
        Assert.Null(AntibodyCombinationStage.SeparationNoteFor("K", "E"));
        Assert.Contains("anti-G", AntibodyCombinationStage.SeparationNoteFor("C", "D"), StringComparison.Ordinal);
        Assert.All(MultipleAntibodySolverStage.CommonRhPairs, p => Assert.Contains(p, MultipleAntibodySolverStage.CommonCombinations));
    }

    [Fact]
    public void CombinationStage_ChecksTheExpectedPatternOfACommonPair()
    {
        // Anti-c 2+ with anti-E 3+ on the R2R2 cells (two of them, so the solver takes both).
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1"),
            RhCell("4", "R2", "R2"), RhCell("5", "R2", "R2"),
            RhCell("6", "r", "r"), RhCell("7", "r", "r"), RhCell("8", "R1", "r"),
        };
        var grades = new[] { "0", "0", "0", "3+", "3+", "2+", "2+", "2+" };
        var context = Score(Context(cells, cells.Select((c, i) => Rx(c.CellNumber, grades[i])).ToList(), Settings()));
        AnalysisPipeline.Run(context, new IAnalysisStage[] { new AntibodyCombinationStage() });

        Assert.Contains("anti-c + anti-E", context.AntibodySolution!.CommonCombinations);
        var pair = Assert.Single(context.Combinations, c => c.Antibodies.Contains("anti-c") && c.Antibodies.Contains("anti-E"));
        Assert.True(pair.CommonPattern);
        Assert.True(pair.PatternFits, pair.SeparationNote);
        Assert.Contains("R1R1", pair.SeparationNote, StringComparison.Ordinal);
    }

    // ── #17 combination-aware identification rule ─────────────────────────

    /// <summary>Anti-c 2+ and anti-K 3+: K+ c+ cells and K+ c- cells, so each antibody is shown alone too.</summary>
    private static AnalysisContext TwoAntibodies(LabSettings settings)
    {
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1", kell: true),
            RhCell("4", "R1", "R1", kell: true), RhCell("5", "r", "r"), RhCell("6", "r", "r"),
            RhCell("7", "r", "r"), RhCell("8", "R1", "R1"), RhCell("9", "R1", "R1", kell: true),
        };
        var grades = new[] { "0", "0", "3+", "3+", "2+", "2+", "2+", "0", "3+" };
        return Context(cells, cells.Select((c, i) => Rx(c.CellNumber, grades[i])).ToList(), settings);
    }

    [Theory]
    [InlineData(1, LabSettings.RuleModeCells)]
    [InlineData(3, LabSettings.RuleModeCells)]
    [InlineData(1, LabSettings.RuleModeFisher)]
    [InlineData(3, LabSettings.RuleModeEither)]
    public void CoAntibodyReactions_CountAsUnavailable_NotAgainst(int n, string mode)
    {
        var context = Score(TwoAntibodies(Settings(n, mode)));

        Assert.Equal(new[] { "anti-K", "anti-c" }, context.AntibodySolution!.Antibodies.OrderBy(a => a, StringComparer.Ordinal));
        var k = context.SuspectedStatistics["anti-K"];
        // The three r r (c+ K-) cells react because of anti-c: unavailable for anti-K, not failures.
        Assert.Equal(3, k.UnavailableNegativeCount);
        Assert.Equal(new[] { "c" }, k.AvoidAntigens);
        Assert.Equal(n, k.IdentificationRequired);
        if (!k.MeetsIdentificationRule)
        {
            Assert.Contains("c-", k.CellsStillNeeded, StringComparison.Ordinal);
            Assert.True(k.NeedPositiveCells + k.NeedNegativeCells > 0);
            if (mode != LabSettings.RuleModeFisher)
                Assert.Contains($"{n} + {n}", k.CellsStillNeeded, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(k.CellsStillNeeded);
        }
        Assert.DoesNotContain("3+3", k.CellsStillNeeded, StringComparison.Ordinal);
    }

    [Fact]
    public void CellsStillNeeded_FollowsTheLabsN()
    {
        var one = Score(TwoAntibodies(Settings(1, LabSettings.RuleModeCells))).SuspectedStatistics["anti-K"];
        var three = Score(TwoAntibodies(Settings(3, LabSettings.RuleModeCells))).SuspectedStatistics["anti-K"];
        // Two nonreactive K- cells (1 and 2... 8 is R1R1 K- too): 1 + 1 is met, 3 + 3 needs no more than one more cell.
        Assert.True(one.MeetsIdentificationRule, one.IdentificationDetail);
        Assert.True(three.NeedNegativeCells <= 1);
        Assert.Equal(0, one.NeedNegativeCells);
    }

    [Fact]
    public void Recommender_PrefersAntigenNegativeCellsThatAlsoLackTheCoAntibodysAntigen()
    {
        var result = new AnalysisResult();
        result.Suspected["anti-K"] = 0.9;
        result.SuspectedStatistics["anti-K"] = new SuspectedStatistics
        {
            IdentificationRequired = 3,
            PositiveAgPositiveCount = 3,
            NegativeAgNegativeCount = 1,
            NeedNegativeCells = 2,
            AvoidAntigens = new List<string> { "c" },
        };
        var panel = new Panel { PanelId = 7, Name = "Panel Z", ExpirationDate = DateTime.Today.AddYears(1).ToString("yyyy-MM-dd") };
        var clear = RhCell("1", "R1", "R1");   // K- c-: nonreactive if only anti-K and anti-c are present
        var blocked = RhCell("2", "r", "r");   // K- c+: anti-c makes it react
        clear.PanelId = blocked.PanelId = 7;
        var recs = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(),
            new[] { (panel, clear), (panel, blocked) });

        var best = Assert.Single(recs);
        Assert.Equal("1", best.CellNumber);
        Assert.Contains("c-", best.Explanation, StringComparison.Ordinal);
    }
}
