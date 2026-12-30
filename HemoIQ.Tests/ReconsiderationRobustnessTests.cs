using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 follow-up to rule-out reconsideration (study batch B10): reconsideration that a wrong best set
/// cannot hide (alternatives, implausible cold members set aside), the weak-batch and reading-error
/// false-negative rates, the lower single-cell threshold, tube-only readings of an antibody seen only by
/// an enhanced method, and ranking reconsidered antibodies by their evidence. Small hand-built panels.
/// </summary>
public class ReconsiderationRobustnessTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "D", "C", "c", "E", "e", "K", "k", "Jka", "Jkb", "Lea", "Leb" };

    private static PanelCell Cell(string number, params (string Antigen, string Value)[] antigens)
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var (antigen, value) in antigens) cell.Antigens[antigen] = value;
        return cell;
    }

    private static Reaction Rx(int runId, string cell, string ahg, string? cc = null, string isPhase = "0") => new()
    {
        RunId = runId, PanelId = PanelId, CellNumber = cell,
        IS = isPhase, C37 = "0", AHG = ahg, CC = cc ?? (ahg == "0" ? "2+" : "NT"),
    };

    private static PanelRun Run(int runId) =>
        new() { RunId = runId, PanelId = PanelId, SpecimenId = "HAND", CreatedDate = "2026-12-01 10:00" };

    private static AnalysisContext Context(List<PanelCell> cells, List<PanelRun> runs, List<Reaction> reactions, LabSettings? settings = null)
    {
        var context = new AnalysisContext("HAND", db: null, updateDb: false, settings: settings ?? LabSettings.CreateDefault())
        {
            Reactions = reactions,
            Runs = runs,
            Contexts = runs.ToDictionary(r => r.RunId, r => new RunContext(r, typedAntigens: Typed)),
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
            Rules = new List<Rule>(),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        return context;
    }

    private static readonly IAnalysisStage[] ThroughIdentificationRule =
    {
        new AdsorptionPairingStage(), new InterferenceStage(), new RuleoutStage(), new DosageEvidenceStage(),
        new CandidateScoringStage(), new ResidualAntibodyStage(), new MultipleAntibodySolverStage(),
        new IdentificationRuleStage(),
    };

    private static IEnumerable<IAnalysisStage> ThroughReconsideration =>
        ThroughIdentificationRule.Append(new RuleoutReconsiderationStage());

    /// <summary>
    /// Anti-K: K+k− cells 1–5 react 2+, K+k− cell 6 is nonreactive (check cell reacting, or failing when
    /// <paramref name="failedCheck"/>), K− cells 7–11 are nonreactive. Anti-K is ruled out on cell 6 alone.
    /// </summary>
    private static AnalysisContext SingleCellAntiK(LabSettings? settings = null, bool failedCheck = false)
    {
        var cells = new List<PanelCell>();
        var rx = new List<Reaction>();
        for (int i = 1; i <= 6; i++)
        {
            cells.Add(Cell(i.ToString(), ("K", "+"), ("e", "+")));
            rx.Add(Rx(10, i.ToString(), i == 6 ? "0" : "2+", i == 6 && failedCheck ? "0" : null));
        }
        for (int i = 7; i <= 11; i++)
        {
            cells.Add(Cell(i.ToString(), ("k", "+"), ("e", "+")));
            rx.Add(Rx(10, i.ToString(), "0"));
        }
        return Context(cells, new List<PanelRun> { Run(10) }, rx, settings);
    }

    // ── Weak batch and reading errors ─────────────────────────────────────

    [Fact]
    public void WeakBatch_EveryAntigenPositiveCell_UsesTheWeakBatchRate()
    {
        var (cells, rx) = (new List<PanelCell> { Cell("1", ("K", "+")) }, new List<Reaction> { Rx(10, "1", "w+") });
        var context = Context(cells, new List<PanelRun> { Run(10) }, rx);
        var normal = LikelihoodScoringStage.ErrorModelFor(context);
        Assert.Equal(0.05, normal.FalseNegative, 6);
        Assert.Equal(0.20, normal.HeterozygousFalseNegative, 6);

        context.WeakReactivity = new WeakReactivityAssessment { IsWeak = true, HeterozygousFalseNegativePercent = 50 };
        var weak = LikelihoodScoringStage.ErrorModelFor(context);
        Assert.Equal(0.50, weak.FalseNegative, 6);
        Assert.Equal(0.50, weak.HeterozygousFalseNegative, 6);
    }

    [Fact]
    public void HeterozygousRate_FromThePanel_NeverGoesBelowTheLabsFalseNegativeRate()
    {
        var context = SingleCellAntiK();
        context.HeterozygousFalseNegativeRates["anti-K"] = 0.01;
        var lr = OrdinalLikelihood.Compute(context, "anti-K", "K")!;
        Assert.Equal(0.05, lr.HeterozygousFalseNegativeUsed, 6);
    }

    // ── Single-cell threshold ─────────────────────────────────────────────

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void SingleDiscordantCell_AmongManyConcordant_UsesTheLowerThreshold_NeverIdentified(int n)
    {
        var settings = LabSettings.CreateDefault();
        settings.IdentificationCellCount = n;
        var context = SingleCellAntiK(settings);
        AnalysisPipeline.Run(context, ThroughReconsideration);

        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        var r = context.ReconsideredRuleouts["anti-K"];
        // Between the single-cell threshold (10) and the main one (100).
        Assert.InRange(r.LikelihoodRatio, LabSettings.DefaultReconsiderationSingleCellLikelihoodRatio, LabSettings.DefaultReconsiderationLikelihoodRatio);
        Assert.True(r.SingleCellThreshold);
        Assert.Equal(LabSettings.DefaultReconsiderationSingleCellLikelihoodRatio, r.Threshold);
        Assert.Contains("only nonreactive K+ cell among 5 reactive K+ cells", r.Reason);
        Assert.Contains("Not identified on this alone", r.Reason);
        var st = context.SuspectedStatistics["anti-K"];
        Assert.False(st.MeetsIdentificationRule);
        Assert.Equal(n, st.IdentificationRequired);
    }

    [Fact]
    public void SingleCellThreshold_Zero_UsesTheMainThreshold()
    {
        var settings = LabSettings.CreateDefault();
        settings.ReconsiderationSingleCellLikelihoodRatio = 0;
        var context = SingleCellAntiK(settings);
        AnalysisPipeline.Run(context, ThroughReconsideration);
        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        Assert.False(context.ReconsideredRuleouts.ContainsKey("anti-K"));
    }

    [Fact]
    public void SingleCellReason_ReducedQualityCell_Qualifies_TwoDonorCellsDoNot()
    {
        var context = SingleCellAntiK(failedCheck: true);
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        var cells = context.DetailedRuleouts["anti-K"];
        var reduced = new HashSet<(int, string)>(cells.Select(c => (c.RunId, c.CellNumber)));
        Assert.Contains("reduced quality", RuleoutReconsiderationStage.SingleCellReason(context, "anti-K", "K", cells, reduced));
        var two = cells.Concat(new[] { new RuleoutDetail { DonorKey = "other", CellNumber = "99", PanelName = "Hand panel" } }).ToList();
        Assert.Null(RuleoutReconsiderationStage.SingleCellReason(context, "anti-K", "K", two, reduced));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-3, 0)]
    [InlineData(1, 2)]
    [InlineData(10, 10)]
    [InlineData(5_000_000, LabSettings.MaxReconsiderationLikelihoodRatio)]
    public void Setting_SingleCellRatio_IsClampedClonedTransferredAndRecorded(int value, int expected)
    {
        var s = LabSettings.CreateDefault();
        Assert.Equal(10, s.ReconsiderationSingleCellLikelihoodRatio);
        Assert.DoesNotContain("ReconsiderationSingleCellLikelihoodRatio", s.ClinicalSettingsJson());
        s.ReconsiderationSingleCellLikelihoodRatio = value;
        s.Clamp();
        Assert.Equal(expected, s.ReconsiderationSingleCellLikelihoodRatio);
        Assert.Equal(expected, s.Clone().ReconsiderationSingleCellLikelihoodRatio);
        if (expected != 10)
            Assert.Contains($"\"ReconsiderationSingleCellLikelihoodRatio\":{expected}", s.ClinicalSettingsJson());
        var json = PreferenceTransfer.Export(s, new DateTime(2026, 12, 30));
        var preview = PreferenceTransfer.Preview(json, LabSettings.CreateDefault());
        if (expected != 10)
            Assert.Equal(expected.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Assert.Single(preview.Changes, c => c.Name == "reconsiderationSingleCellLikelihoodRatio").After);
    }

    // ── Method mismatch ───────────────────────────────────────────────────

    /// <summary>K+k− cells 1–4 react only in PEG (run 10); K+k− cells 5–6 were read by tube AHG only (run 11) and are nonreactive.</summary>
    private static AnalysisContext PegOnlyAntiK(bool alsoTube = false)
    {
        var cells = new List<PanelCell>();
        var rx = new List<Reaction>();
        for (int i = 1; i <= 4; i++)
        {
            cells.Add(Cell(i.ToString(), ("K", "+")));
            var r = Rx(10, i.ToString(), alsoTube ? "1+" : "0", "2+");
            r.ExtraPhases["PEG"] = "2+";
            rx.Add(r);
        }
        for (int i = 5; i <= 6; i++) { cells.Add(Cell(i.ToString(), ("K", "+"))); rx.Add(Rx(11, i.ToString(), "0")); }
        for (int i = 7; i <= 11; i++)
        {
            cells.Add(Cell(i.ToString(), ("k", "+")));
            var r = Rx(10, i.ToString(), "0");
            r.ExtraPhases["PEG"] = "0";
            rx.Add(r);
        }
        return Context(cells, new List<PanelRun> { Run(10), Run(11) }, rx);
    }

    [Fact]
    public void MethodMismatch_TubeOnlyCells_AreLowSensitivityEvidence_AndTheRuleoutIsReconsidered()
    {
        var context = PegOnlyAntiK();
        AnalysisPipeline.Run(context, ThroughReconsideration);
        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        var lr = OrdinalLikelihood.Compute(context, "anti-K", "K")!;
        Assert.Equal(2, lr.LowSensitivityReadings);
        Assert.Contains("tube AHG only", lr.ErrorModel);
        // With firm tube readings (5% false-negative) the two cells would leave the ratio near 2:1.
        Assert.True(lr.LikelihoodRatio > LabSettings.DefaultReconsiderationLikelihoodRatio);
        var r = context.ReconsideredRuleouts["anti-K"];
        Assert.Contains("low-sensitivity evidence", r.Reason);
        Assert.False(r.SingleCellThreshold); // two rule-out cells
    }

    [Fact]
    public void MethodMismatch_DoesNotApply_WhenTheAntibodyAlsoReactsInTube()
    {
        var context = PegOnlyAntiK(alsoTube: true);
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        var lr = OrdinalLikelihood.Compute(context, "anti-K", "K")!;
        Assert.Equal(0, lr.LowSensitivityReadings);
        Assert.DoesNotContain("tube AHG only", lr.ErrorModel);
    }

    // ── Robust explaining set ─────────────────────────────────────────────

    /// <summary>
    /// Anti-Jka (IgG, AHG only): Jk(a+b−) cells 1–5 react 2+, Jk(a+b−) cell 6 nonreactive with a failed check
    /// cell, Jk(a−b+) cells 7–11 nonreactive. Every reactive cell is also Lea+, and so is one nonreactive cell.
    /// </summary>
    private static AnalysisContext JkaUnderLea()
    {
        var cells = new List<PanelCell>();
        var rx = new List<Reaction>();
        for (int i = 1; i <= 6; i++)
        {
            cells.Add(Cell(i.ToString(), ("Jka", "+"), ("Lea", i <= 5 ? "+" : "-"), ("e", "+")));
            rx.Add(Rx(10, i.ToString(), i == 6 ? "0" : "2+", i == 6 ? "0" : null));
        }
        for (int i = 7; i <= 11; i++)
        {
            cells.Add(Cell(i.ToString(), ("Jkb", "+"), ("Lea", i == 7 ? "+" : "-"), ("e", "+")));
            rx.Add(Rx(10, i.ToString(), "0"));
        }
        return Context(cells, new List<PanelRun> { Run(10) }, rx);
    }

    [Fact]
    public void ImplausibleMember_ColdSpecificityExplainingWarmOnlyReactions()
    {
        var context = JkaUnderLea();
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        Assert.Contains("usually a cold antibody", RuleoutReconsiderationStage.ImplausibleMember(context, "anti-Lea"));
        Assert.Null(RuleoutReconsiderationStage.ImplausibleMember(context, "anti-Jka")); // not a cold specificity
        // An IS reaction on a Lea+ cell makes anti-Lea plausible again.
        context.ScoringByRun[10].First(r => r.CellNumber == "1").IS = "1+";
        Assert.Null(RuleoutReconsiderationStage.ImplausibleMember(context, "anti-Lea"));
    }

    [Fact]
    public void WrongBestSet_WithAnImplausibleColdMember_DoesNotHideTheFalseNegativeRuleout()
    {
        var context = JkaUnderLea();
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        // A wrong set: anti-Lea explains every reactive cell, so the cells it leaves hold no Jka evidence.
        context.AntibodySolution = new AntibodySetSolution
        {
            Antibodies = new List<string> { "anti-Lea" },
            Alternatives = new List<List<string>> { new() { "anti-Lea", "anti-E" } },
        };
        var sets = RuleoutReconsiderationStage.ExplainingSets(context);
        Assert.Equal(new[] { "anti-Lea" }, sets[0].Members);
        Assert.Contains(sets, s => s.Members.Count == 0 && s.SetAside.Count == 1);
        Assert.Contains(sets, s => s.Members.SequenceEqual(new[] { "anti-E" }));

        new RuleoutReconsiderationStage().Execute(context);
        var r = context.ReconsideredRuleouts["anti-Jka"];
        Assert.Single(r.SetAside);
        Assert.Contains("anti-Lea, usually a cold antibody", r.Reason);
        Assert.Contains("explaining sets read", r.Reason);
        Assert.True(r.SingleCellThreshold);
        Assert.False(context.SuspectedStatistics["anti-Jka"].MeetsIdentificationRule);

        // Read on the best set alone, no reactive Jka+ cell would be left to weigh.
        var lea = OrdinalLikelihood.Compute(context, "anti-Jka", "Jka",
            (ctx, cell) => !(cell.HasTypedAntigen("Lea") && ctx.IsAntigenPresent(cell, "Lea")));
        Assert.True(lea == null || lea.Counts.AgPositiveReactive + lea.Counts.HeterozygousReactive < RuleoutReconsiderationStage.MinReactiveAntigenPositive);
    }

    // ── Ranking ───────────────────────────────────────────────────────────

    [Fact]
    public void ReconsideredAntibody_RanksAboveConflictingSuspects_BelowOnesMeetingTheRuleCleanly()
    {
        var context = SingleCellAntiK();
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        context.AntibodySolution = null;
        // A suspect meeting the rule with no conflict, and one with a conflicting cell, both above anti-K's score.
        context.Suspected["anti-C"] = 0.90;
        context.SuspectedStatistics["anti-C"] = new SuspectedStatistics { CombinedScore = 0.90, MeetsIdentificationRule = true };
        context.Suspected["anti-E"] = 0.95;
        context.SuspectedStatistics["anti-E"] = new SuspectedStatistics { CombinedScore = 0.95, ConflictingCells = new List<string> { "Hand panel cell 3" } };
        new RuleoutReconsiderationStage().Execute(context);

        var k = context.Suspected["anti-K"];
        Assert.True(k < context.Suspected["anti-C"]);
        Assert.True(k > context.Suspected["anti-E"]);
        Assert.Equal(context.Suspected["anti-E"], context.SuspectedStatistics["anti-E"].CombinedScore);
        Assert.Equal(0.95, context.SuspectedStatistics["anti-E"].UnadjustedScore);
        Assert.Contains("Ranked below anti-K", context.SuspectedStatistics["anti-E"].RankNote);
        Assert.Equal(new[] { "anti-E" }, context.ReconsideredRuleouts["anti-K"].RankedAbove);
        Assert.Contains("Ranked by its evidence above anti-E", context.SuspectedStatistics["anti-K"].RankNote);
        Assert.False(context.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
    }

    [Fact]
    public void OutranksBecause_NeverAboveACleanRuleMeeter()
    {
        var context = SingleCellAntiK();
        AnalysisPipeline.Run(context, ThroughIdentificationRule);
        context.SuspectedStatistics["anti-C"] = new SuspectedStatistics { MeetsIdentificationRule = true };
        var strong = new ReconsideredRuleout { Antibody = "anti-K", Log10LikelihoodRatio = 99 };
        Assert.Null(RuleoutReconsiderationStage.OutranksBecause(context, strong, "anti-C"));
        context.SuspectedStatistics["anti-C"].ConflictingCells.Add("cell 1");
        Assert.NotNull(RuleoutReconsiderationStage.OutranksBecause(context, strong, "anti-C"));
    }
}
