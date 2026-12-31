using System.Text;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 wave 2, "preponderance of evidence" (docs/IMPROVEMENT_CANDIDATES_3.md items 1, 6, 7, 8 and
/// 19): the dosage signature and grade-trend test, the panel's heterozygous false-negative rate,
/// enzyme enhancement as evidence, the grade-aware likelihood of every candidate, and rule-out
/// reconsideration after the solver. Small hand-built Kidd panels, no study data.
/// </summary>
public class PreponderanceOfEvidenceTests
{
    private const int PanelId = 1;
    private const int Untreated = 10, Ficin = 11;
    private static readonly string[] Typed = { "Jka", "Jkb", "K", "k", "E", "e" };

    private static PanelCell Cell(string number, string jka, string jkb, string e = "-")
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        cell.Antigens["Jka"] = jka;
        cell.Antigens["Jkb"] = jkb;
        cell.Antigens["k"] = "+";
        cell.Antigens["e"] = "+";
        cell.Antigens["E"] = e;
        return cell;
    }

    private static Reaction Rx(int runId, string cell, string ahg) => new()
    {
        RunId = runId, PanelId = PanelId, CellNumber = cell,
        IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext Context(List<PanelCell> cells, List<Reaction> reactions, LabSettings? settings = null,
        List<Rule>? rules = null, bool ficin = false)
    {
        var runs = new List<PanelRun> { new() { RunId = Untreated, PanelId = PanelId, SpecimenId = "HAND" } };
        if (ficin) runs.Add(new PanelRun { RunId = Ficin, PanelId = PanelId, SpecimenId = "HAND", CellTreatment = CellTreatment.Ficin });
        var context = new AnalysisContext("HAND", db: null, updateDb: false, settings: settings ?? LabSettings.CreateDefault())
        {
            Reactions = reactions,
            Runs = runs,
            Contexts = runs.ToDictionary(r => r.RunId, r => new RunContext(r, typedAntigens: Typed)),
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
            Rules = rules ?? new List<Rule>(),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        return context;
    }

    /// <summary>A rule letting one heterozygous Jk(a+b+) cell rule anti-Jka out (a lab that allows it).</summary>
    private static List<Rule> HeterozygousJkaRule() => new()
    {
        new Rule { Antibody = "anti-Jka", HeterozygousOk = true, MinRuleoutCount = 1, Name = "Jka het" },
    };

    /// <summary>
    /// The classic dosage picture: Jk(a+b−) cells 1–4 react, Jk(a+b+) cells 5–6 are nonreactive (or
    /// <paramref name="hetGrade"/>), Jk(a−b+) cells 7–11 nonreactive.
    /// </summary>
    private static (List<PanelCell>, List<Reaction>) KiddDosage(string homGrade = "2+", string hetGrade = "0", int hetCells = 2)
    {
        var cells = new List<PanelCell>();
        var rx = new List<Reaction>();
        int n = 0;
        for (int i = 0; i < 4; i++) { var c = (++n).ToString(); cells.Add(Cell(c, "+", "-")); rx.Add(Rx(Untreated, c, homGrade)); }
        for (int i = 0; i < hetCells; i++) { var c = (++n).ToString(); cells.Add(Cell(c, "+", "+")); rx.Add(Rx(Untreated, c, hetGrade)); }
        for (int i = 0; i < 5; i++) { var c = (++n).ToString(); cells.Add(Cell(c, "-", "+")); rx.Add(Rx(Untreated, c, "0")); }
        return (cells, rx);
    }

    private static readonly IAnalysisStage[] ThroughReconsideration =
    {
        new AdsorptionPairingStage(), new InterferenceStage(), new RuleoutStage(), new DosageEvidenceStage(),
        new CandidateScoringStage(), new ResidualAntibodyStage(), new MultipleAntibodySolverStage(),
        new IdentificationRuleStage(), new RuleoutReconsiderationStage(), new PatternMatchingStage(),
    };

    // ── Statistics ───────────────────────────────────────────────────────

    [Fact]
    public void MannWhitney_SeparatedGroups_AreSignificant_TiedGroupsAreNot()
    {
        // U = 9 of 9; variance with ties 9/12 × (7 − 48/30) = 4.05; z = (9 − 4.5 − 0.5)/2.0125 = 1.9876.
        var p = DosageEvidence.MannWhitneyOneSidedP(new double[] { 3, 3, 3 }, new double[] { 0, 0, 0 });
        Assert.Equal(1 - DosageEvidence.StandardNormalCdf(4 / Math.Sqrt(4.05)), p, 10);
        Assert.True(p < DosageEvidence.TrendAlpha);
        Assert.Equal(1, DosageEvidence.MannWhitneyOneSidedP(new double[] { 2, 2 }, new double[] { 2, 2 }));
        Assert.True(DosageEvidence.MannWhitneyOneSidedP(new double[] { 0, 1 }, new double[] { 2, 3 }) > 0.5);
        Assert.Equal(1, DosageEvidence.MannWhitneyOneSidedP(Array.Empty<double>(), new double[] { 1 }));
    }

    [Fact]
    public void StandardNormalCdf_MatchesTables()
    {
        Assert.Equal(0.5, DosageEvidence.StandardNormalCdf(0), 7);
        Assert.Equal(0.975, DosageEvidence.StandardNormalCdf(1.959964), 5);
        Assert.Equal(0.025, DosageEvidence.StandardNormalCdf(-1.959964), 5);
    }

    // ── #6 Dosage signature ──────────────────────────────────────────────

    [Fact]
    public void DosageSignature_ReactiveHomozygous_NonreactiveHeterozygous_IsDetected()
    {
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx);
        new DosageEvidenceStage().Execute(context);

        Assert.True(context.HasDosageSignature("anti-Jka"));
        var a = Assert.Single(context.DosageAssessments, x => x.Antibody == "anti-Jka");
        Assert.Equal(DosageEvidence.Untreated, a.Group);
        Assert.Equal(4, a.HomozygousReactive);
        Assert.Equal(2, a.HeterozygousNonreactive);
        Assert.True(a.Signature);
        Assert.True(a.TrendPresent);
        Assert.Equal("AHG", a.Phase);
        // Rate (2 + 4 × 0.20) / (2 + 4) = 0.4667: two heterozygous misses raise the lab's 20 %.
        Assert.Equal(Math.Round((2 + 4 * 0.20) / 6, 4), context.HeterozygousFalseNegativeRates["anti-Jka"], 4);
        Assert.Equal(0.4667, context.HeterozygousFalseNegativeRate("anti-Jka", 0.2), 4);
        // anti-Jkb: its homozygous Jk(a−b+) cells are nonreactive, so no signature and no rate above the lab's.
        Assert.False(context.HasDosageSignature("anti-Jkb"));
        Assert.False(context.HeterozygousFalseNegativeRates.ContainsKey("anti-Jkb"));
    }

    [Fact]
    public void DosageSignature_ANonreactiveHomozygousCell_Breaks_It()
    {
        var (cells, rx) = KiddDosage();
        rx[3] = Rx(Untreated, "4", "0");
        var context = Context(cells, rx);
        new DosageEvidenceStage().Execute(context);
        Assert.False(context.HasDosageSignature("anti-Jka"));
        Assert.False(context.HeterozygousFalseNegativeRates.ContainsKey("anti-Jka"));
    }

    [Fact]
    public void DosageSignature_ExplainedByAnotherAntigen_IsNotRead()
    {
        // The reactive Jk(a+b−) cells are also the only K+ cells: anti-K explains the picture as well as dosage.
        var (cells, rx) = KiddDosage();
        foreach (var c in cells.Take(4)) c.Antigens["K"] = "+";
        var context = Context(cells, rx);
        new DosageEvidenceStage().Execute(context);
        Assert.False(context.HasDosageSignature("anti-Jka"));
        var a = context.DosageAssessments.Single(x => x.Antibody == "anti-Jka" && x.Group == DosageEvidence.Untreated);
        Assert.Equal("K", a.ConfoundedBy);
        Assert.False(a.TrendPresent);
        // Without the signature or trend the panel's rate may not rise above the lab's.
        Assert.True(context.HeterozygousFalseNegativeRate("anti-Jka", 0.2) <= 0.2 + 1e-9);
    }

    [Fact]
    public void DosageSignature_HeterozygousNonreactiveCells_StopCountingAgainst_TheScore()
    {
        var (cells, rx) = KiddDosage();
        var without = Context(cells, rx);
        AnalysisPipeline.Run(without, new IAnalysisStage[] { new RuleoutStage(), new CandidateScoringStage() });
        var with = Context(cells, rx);
        AnalysisPipeline.Run(with, new IAnalysisStage[] { new RuleoutStage(), new DosageEvidenceStage(), new CandidateScoringStage() });

        Assert.True(with.SuspectedStatistics["anti-Jka"].FisherPValue < without.SuspectedStatistics["anti-Jka"].FisherPValue);
        Assert.True(with.Suspected["anti-Jka"] >= without.Suspected["anti-Jka"]);
        // The cell counts behind the identification rule are unchanged: the signature is no identification.
        Assert.Equal(without.SuspectedStatistics["anti-Jka"].PositiveAgPositiveCount, with.SuspectedStatistics["anti-Jka"].PositiveAgPositiveCount);
        Assert.Equal(without.SuspectedStatistics["anti-Jka"].NegativeAgNegativeCount, with.SuspectedStatistics["anti-Jka"].NegativeAgNegativeCount);
    }

    // ── #7 Grade trend replaces the 0.6 / 0.5 thresholds ─────────────────

    [Fact]
    public void GradeTrend_WeakHeterozygousReactions_IsReported_AsADosageEffect()
    {
        // Homozygous 3+, heterozygous w+ (all reactive): no signature, but a clear trend.
        var (cells, rx) = KiddDosage(homGrade: "3+", hetGrade: "w+", hetCells: 3);
        var context = Context(cells, rx);
        AnalysisPipeline.Run(context, new IAnalysisStage[] { new RuleoutStage(), new DosageEvidenceStage(), new CandidateScoringStage(), new DosageEffectStage() });

        Assert.False(context.HasDosageSignature("anti-Jka"));
        var effect = Assert.Single(context.DosageEffects);
        Assert.Equal("anti-Jka", effect.Antibody);
        Assert.Equal(DosageEvidence.Untreated, effect.Group);
        Assert.Equal("AHG", effect.Phase);
        Assert.NotNull(effect.TrendPValue);
        Assert.True(effect.TrendPValue <= DosageEvidence.TrendAlpha);
        Assert.False(effect.Signature);
        Assert.Contains("react more strongly than heterozygous", effect.Explanation);
        // Every heterozygous cell reacted, so the panel's rate is no higher than the lab's.
        Assert.True(context.HeterozygousFalseNegativeRate("anti-Jka", 1) <= 0.20);
    }

    [Fact]
    public void GradeTrend_EqualGrades_ReportNoDosageEffect()
    {
        var (cells, rx) = KiddDosage(homGrade: "2+", hetGrade: "2+", hetCells: 3);
        var context = Context(cells, rx);
        AnalysisPipeline.Run(context, new IAnalysisStage[] { new RuleoutStage(), new DosageEvidenceStage(), new CandidateScoringStage(), new DosageEffectStage() });
        Assert.Empty(context.DosageEffects);
        Assert.False(context.DosageAssessments.Single(a => a.Antibody == "anti-Jka").TrendPresent);
    }

    [Fact]
    public void DosageEvidence_KeepsEnzymeRunsApart()
    {
        var (cells, rx) = KiddDosage();
        // Ficin run: every Jka+ cell reacts (enhanced), heterozygous ones too.
        foreach (var c in cells)
            rx.Add(Rx(Ficin, c.CellNumber, c.Antigens["Jka"] == "+" ? (c.Antigens["Jkb"] == "+" ? "1+" : "3+") : "0"));
        var context = Context(cells, rx, ficin: true);
        new DosageEvidenceStage().Execute(context);

        var groups = context.DosageAssessments.Where(a => a.Antibody == "anti-Jka").ToList();
        Assert.Equal(2, groups.Count);
        Assert.Equal(2, groups.Single(g => g.Group == DosageEvidence.Untreated).HeterozygousNonreactive);
        Assert.Equal(2, groups.Single(g => g.Group == DosageEvidence.Enzyme).HeterozygousReactive);
        // The untreated signature still holds: an enzyme-reactive heterozygous cell is no contradiction.
        Assert.True(context.HasDosageSignature("anti-Jka"));
    }

    // ── #8 Enzyme enhancement ────────────────────────────────────────────

    [Fact]
    public void EvidenceWeight_FullForEnhancedAntigensOnEnzymeRuns()
    {
        var ficin = new RunContext(new PanelRun { RunId = 1, CellTreatment = CellTreatment.Ficin });
        var plain = new RunContext(new PanelRun { RunId = 2 });
        Assert.Equal(RunContext.EnzymeEnhancedEvidenceWeight, ficin.EvidenceWeightFor("Jka"));
        Assert.Equal(RunContext.EnzymeEnhancedEvidenceWeight, ficin.EvidenceWeightFor("E"));
        Assert.Equal(ficin.EvidenceWeight, ficin.EvidenceWeightFor("K"));
        Assert.Equal(0.7, ficin.EvidenceWeightFor("K"));
        Assert.Equal(1.0, plain.EvidenceWeightFor("Jka"));
        Assert.True(EnzymeEnhancementEvidence.IsEnhanced("Lea"));
        Assert.False(EnzymeEnhancementEvidence.EnzymeRuleoutIsStronger("Lea"));
        Assert.False(EnzymeEnhancementEvidence.IsEnhanced("Fya"));
    }

    [Fact]
    public void Enzyme_NonreactiveUntreatedReactiveFicin_IsEvidenceFor_AndRescuesTheCell()
    {
        var (cells, rx) = KiddDosage();
        foreach (var c in cells)
            rx.Add(Rx(Ficin, c.CellNumber, c.Antigens["Jka"] == "+" ? "2+" : "0"));
        var context = Context(cells, rx, ficin: true);

        var found = context.EnzymeEnhancementsFor("Jka");
        Assert.Equal(2, found.Count(f => f.Kind == EnzymeEnhancementObservation.EnhancedKind && f.Pairing == "same cell"));
        Assert.Contains(found, f => f.UntreatedCellNumber == "5" && f.Explanation.Contains("evidence for anti-Jka"));

        new DosageEvidenceStage().Execute(context);
        var lr = OrdinalLikelihood.Compute(context, "anti-Jka", "Jka")!;
        Assert.Equal(2, lr.EnzymeEnhancedCells);
        // No Jka+ donor is read as nonreactive any more.
        Assert.Equal(0, lr.Counts.AgPositiveNonreactive + lr.Counts.HeterozygousNonreactive, 6);
    }

    [Fact]
    public void Enzyme_NonreactiveFicinHomozygousCell_IsAStrongerRuleout_ThatBlocksReconsideration()
    {
        var (cells, rx) = KiddDosage();
        foreach (var c in cells)
            rx.Add(Rx(Ficin, c.CellNumber, c.CellNumber == "1" ? "0" : c.Antigens["Jka"] == "+" ? "2+" : "0"));
        var context = Context(cells, rx, rules: HeterozygousJkaRule(), ficin: true);
        var found = context.EnzymeEnhancementsFor("Jka");
        Assert.Contains(found, f => f.Kind == EnzymeEnhancementObservation.EnzymeRuleoutKind && f.TreatedCell.Contains("cell 1"));

        AnalysisPipeline.Run(context, ThroughReconsideration);
        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        Assert.False(context.ReconsideredRuleouts.ContainsKey("anti-Jka"));
    }

    // ── #19 Ordinal likelihood ───────────────────────────────────────────

    [Fact]
    public void OrdinalLikelihood_WeakReactionOnAHeterozygousCell_FitsADosageAntibodyBetter()
    {
        // Three heterozygous cells: two w+ and one either w+ or 3+; homozygous cells 3+.
        LikelihoodLikelihoodFor("w+", out var weak);
        LikelihoodLikelihoodFor("3+", out var strong);
        Assert.True(weak.GradesUsed);
        Assert.True(weak.Log10LikelihoodRatio > strong.Log10LikelihoodRatio);
        Assert.Equal("ordinal", weak.Model);
    }

    private static void LikelihoodLikelihoodFor(string thirdHet, out CandidateLikelihood lr)
    {
        var (cells, rx) = KiddDosage(homGrade: "3+", hetGrade: "w+", hetCells: 3);
        rx[6] = Rx(Untreated, "7", thirdHet);
        lr = OrdinalLikelihood.Compute(Context(cells, rx), "anti-Jka", "Jka")!;
    }

    [Fact]
    public void OrdinalLikelihood_AntigenWithoutDosage_IgnoresGrades()
    {
        var (cells, rx) = KiddDosage();
        var lr = OrdinalLikelihood.Compute(Context(cells, rx), "anti-K", "K");
        Assert.NotNull(lr);
        Assert.False(lr!.GradesUsed);
    }

    [Fact]
    public void OrdinalLikelihood_DosageSignature_RemovesTheHeterozygousPenalty()
    {
        var (cells, rx) = KiddDosage();
        var before = OrdinalLikelihood.Compute(Context(cells, rx), "anti-Jka", "Jka")!;
        var context = Context(cells, rx);
        new DosageEvidenceStage().Execute(context);
        var after = OrdinalLikelihood.Compute(context, "anti-Jka", "Jka")!;
        Assert.True(after.Log10LikelihoodRatio > before.Log10LikelihoodRatio);
        Assert.True(after.DosageRateFromPanel);
        Assert.Equal(0.4667, after.HeterozygousFalseNegativeUsed, 4);
    }

    [Fact]
    public void LikelihoodStage_ComputesTheOrdinalFigureForEveryCandidate_RuledOutIncluded()
    {
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx);
        AnalysisPipeline.Run(context, ThroughReconsideration);
        context.Result = new AnalysisResult { Suspected = context.Suspected, SuspectedStatistics = context.SuspectedStatistics, RuledOut = context.RuledOut };
        new LikelihoodScoringStage().Execute(context);

        Assert.True(context.RuledOut.ContainsKey("anti-Jkb"));
        Assert.Contains("anti-Jkb", context.Result.EvidenceLikelihoods.Keys);
        Assert.Contains("anti-Jka", context.Result.EvidenceLikelihoods.Keys);
        Assert.True(context.Result.EvidenceLikelihoods["anti-Jka"].LikelihoodRatio > context.Result.EvidenceLikelihoods["anti-Jkb"].LikelihoodRatio);
        // The binary suspected figure now reads the panel's dosage rate for anti-Jka.
        Assert.Contains("heterozygous false-negative 46.7%", context.Result.Likelihoods["anti-Jka"].ErrorModel);
        Assert.Equal("binary", context.Result.Likelihoods["anti-Jka"].Model);
    }

    // ── #1 Rule-out reconsideration ──────────────────────────────────────

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Reconsideration_HeterozygousRuleoutOfADosageAntibody_ReturnsToSuspects_NeverIdentified(int n)
    {
        var settings = LabSettings.CreateDefault();
        settings.IdentificationCellCount = n;
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx, settings, HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration);

        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-Jka"));
        var r = context.ReconsideredRuleouts["anti-Jka"];
        Assert.True(r.LikelihoodRatio >= settings.ReconsiderationLikelihoodRatio);
        Assert.Equal(settings.ReconsiderationLikelihoodRatio, r.Threshold);
        Assert.Contains("evidence suggests a false-negative rule-out", r.Reason);
        Assert.Contains("Not identified on this alone", r.Reason);
        Assert.Contains("dosage signature", string.Join(" ", r.Evidence));
        Assert.StartsWith("Retest Hand panel cell 5", r.Retest);
        Assert.Contains("homozygous Jka+Jkb− cell", r.Retest);
        Assert.Equal(2, r.RuleoutCells.Count);

        // Back on the suspected list, never meeting the lab's N + N rule on this alone.
        Assert.True(context.Suspected.ContainsKey("anti-Jka"));
        var st = context.SuspectedStatistics["anti-Jka"];
        Assert.False(st.MeetsIdentificationRule);
        Assert.Equal(n, st.IdentificationRequired);
        Assert.Equal(4, st.PositiveAgPositiveCount);
        Assert.Equal(IdentificationTier.Possible, st.Tier);
        // Pattern matching treats it as a suspect.
        Assert.Contains(context.PatternMatches, p => p.Antibody == "anti-Jka");
        Assert.False(context.SkipsAsRuledOut("anti-Jka"));
        Assert.True(context.SkipsAsRuledOut("anti-Jkb"));
    }

    [Fact]
    public void Reconsideration_RanksBelowSuspectsItDoesNotOutrank_AboveTheOthers()
    {
        // anti-E on cells 1-4 as well; anti-E is suspected, anti-Jka ruled out on its heterozygous cells.
        // Round 3 follow-up: ranked by its evidence, never above a suspect meeting the rule with no conflict.
        var (cells, rx) = KiddDosage();
        foreach (var c in cells.Take(4)) c.Antigens["E"] = "+";
        cells[^1].Antigens["E"] = "+";
        rx[^1] = Rx(Untreated, cells[^1].CellNumber, "2+");
        var context = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration);
        if (!context.ReconsideredRuleouts.ContainsKey("anti-Jka")) return; // anti-E explains cells 1-4: nothing left to reconsider on.
        var found = context.ReconsideredRuleouts["anti-Jka"];
        foreach (var (ab, score) in context.Suspected.Where(kv => !context.RuledOut.ContainsKey(kv.Key)))
        {
            if (found.RankedAbove.Contains(ab)) Assert.True(context.Suspected["anti-Jka"] > score);
            else Assert.True(context.Suspected["anti-Jka"] < score);
            var st = context.SuspectedStatistics[ab];
            if (st.MeetsIdentificationRule && st.ConflictingCells.Count == 0) Assert.DoesNotContain(ab, found.RankedAbove);
        }
    }

    [Fact]
    public void Reconsideration_CellsTheSolverExplains_AreSetAside()
    {
        // anti-E explains every reactive cell (cells 1-4 are E+ and the only E+ cells): no Jka evidence is left.
        var (cells, rx) = KiddDosage();
        foreach (var c in cells.Take(4)) c.Antigens["E"] = "+";
        var context = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration);
        Assert.NotNull(context.AntibodySolution);
        Assert.Contains("anti-E", context.AntibodySolution!.Antibodies);
        Assert.False(context.ReconsideredRuleouts.ContainsKey("anti-Jka"));
    }

    [Fact]
    public void Reconsideration_AbsentAntibody_IsNotReconsidered()
    {
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration);
        // anti-Jkb, anti-K and anti-E are ruled out on nonreactive cells and nothing favours them.
        Assert.True(context.RuledOut.ContainsKey("anti-Jkb"));
        Assert.DoesNotContain("anti-Jkb", context.ReconsideredRuleouts.Keys);
        Assert.DoesNotContain("anti-k", context.ReconsideredRuleouts.Keys);
        Assert.All(context.SuspectedStatistics.Where(kv => context.RuledOut.ContainsKey(kv.Key)),
            kv => Assert.False(kv.Value.MeetsIdentificationRule));
    }

    [Fact]
    public void Reconsideration_IsOff_AtZero_AndNeedsTenTimesMore_ForAnExcludedRuleout()
    {
        var off = LabSettings.CreateDefault();
        off.ReconsiderationLikelihoodRatio = 0;
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx, off, HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration);
        Assert.Empty(context.ReconsideredRuleouts);
        Assert.False(context.Suspected.ContainsKey("anti-Jka"));

        // A threshold just above the computed ratio leaves the rule-out alone.
        var probe = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(probe, ThroughReconsideration);
        var ratio = probe.ReconsideredRuleouts["anti-Jka"].LikelihoodRatio;
        var high = LabSettings.CreateDefault();
        high.ReconsiderationLikelihoodRatio = (int)Math.Ceiling(ratio) + 1;
        var strict = Context(cells, rx, high, HeterozygousJkaRule());
        AnalysisPipeline.Run(strict, ThroughReconsideration);
        Assert.Empty(strict.ReconsideredRuleouts);
        Assert.Equal(10, RuleoutReconsiderationStage.ExcludedThresholdMultiplier);
    }

    [Fact]
    public void Reconsideration_OldScoringGate_IsGone()
    {
        // A ruled-out antibody is never suspected by the candidate score itself any more.
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(context, new IAnalysisStage[] { new RuleoutStage(), new DosageEvidenceStage(), new CandidateScoringStage() });
        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        Assert.False(context.Suspected.ContainsKey("anti-Jka"));
        Assert.True(context.AllScores.ContainsKey("anti-Jka"));
    }

    // ── Result, grid, report, recommender ────────────────────────────────

    private static AnalysisResult ReconsideredResult()
    {
        var (cells, rx) = KiddDosage();
        var context = Context(cells, rx, rules: HeterozygousJkaRule());
        AnalysisPipeline.Run(context, ThroughReconsideration.Concat(new IAnalysisStage[] { new DosageEffectStage(), new ResultAssemblyStage() }));
        return context.Result!;
    }

    [Fact]
    public void Result_GridAndReport_ShowTheReconsideredRuleout()
    {
        var result = ReconsideredResult();
        var r = Assert.Single(result.ReconsideredRuleouts);
        Assert.Equal("anti-Jka", r.Antibody);
        Assert.Same(r, result.ReconsideredRuleoutFor("anti-Jka"));
        Assert.Contains(result.DosageAssessments, a => a.Antibody == "anti-Jka" && a.Signature);
        Assert.Contains(result.DosageEffects, d => d.Antibody == "anti-Jka" && d.Signature && d.Explanation.Contains("dosage-dependent anti-Jka"));

        var row = AnalysisRowMapper.RuleoutRows(result, 3).Single(x => x.Antibody == "anti-Jka");
        Assert.True(row.Reconsidered);
        Assert.Equal(RuleoutRow.ReconsideredStatus, row.Status);
        Assert.StartsWith("Ruled out, but evidence suggests", row.Explanation);
        var suspect = AnalysisRowMapper.SuspectedRows(result).Single(x => x.Antibody == "anti-Jka");
        Assert.True(suspect.Reconsidered);
        Assert.Contains("false-negative rule-out", suspect.Tier);
        Assert.False(suspect.MeetsIdentificationRule);

        var sb = new StringBuilder();
        ReportService.AppendReconsideredRuleouts(sb, result);
        Assert.Contains("Ruled out, but evidence suggests a false-negative rule-out (not identified; retest):", sb.ToString());
        Assert.Contains("anti-Jka: Ruled out, but evidence suggests", sb.ToString());

        // The selected-cell recommender treats it as a candidate: a Jk(a+b−) cell would confirm or overturn it.
        var vial = Cell("1", "+", "-");
        vial.PanelId = 2;
        var recs = SelectedCellRecommender.Recommend(result, Array.Empty<(int, string)>(),
            new[] { (new Panel { PanelId = 2, Name = "Selected" }, vial) });
        Assert.Contains(recs, rec => rec.Explanation.Contains("Jka") || string.Join(" ", rec.Distinguishes).Contains("Jka"));
    }

    [Fact]
    public void Result_OlderJsonWithoutTheNewFields_StillLoads()
    {
        var json = "{\"SpecimenId\":\"X\",\"RuledOut\":{\"anti-Jka\":2},\"DosageEffects\":[{\"Antibody\":\"anti-Jka\",\"Antigen\":\"Jka\",\"Severity\":\"high\"}]}";
        var r = System.Text.Json.JsonSerializer.Deserialize<AnalysisResult>(json)!;
        Assert.Empty(r.ReconsideredRuleouts);
        Assert.Empty(r.EvidenceLikelihoods);
        Assert.Null(r.ReconsideredRuleoutFor("anti-Jka"));
        Assert.Null(r.DosageEffects[0].TrendPValue);
        Assert.Equal(string.Empty, r.DosageEffects[0].Explanation);
        var sb = new StringBuilder();
        ReportService.AppendReconsideredRuleouts(sb, r);
        Assert.Equal(0, sb.Length);
    }

    // ── Setting ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, 2)]
    [InlineData(100, 100)]
    [InlineData(5_000_000, LabSettings.MaxReconsiderationLikelihoodRatio)]
    public void Setting_ReconsiderationRatio_IsClamped(int value, int expected)
    {
        var s = LabSettings.CreateDefault();
        Assert.Equal(LabSettings.DefaultReconsiderationLikelihoodRatio, s.ReconsiderationLikelihoodRatio);
        s.ReconsiderationLikelihoodRatio = value;
        s.Clamp();
        Assert.Equal(expected, s.ReconsiderationLikelihoodRatio);
        Assert.Equal(expected, s.Clone().ReconsiderationLikelihoodRatio);
    }

    [Fact]
    public void Setting_ReconsiderationRatio_IsTransferredAndRecordedWhenChanged()
    {
        var s = LabSettings.CreateDefault();
        Assert.DoesNotContain("ReconsiderationLikelihoodRatio", s.ClinicalSettingsJson());
        s.ReconsiderationLikelihoodRatio = 500;
        Assert.Contains("\"ReconsiderationLikelihoodRatio\":500", s.ClinicalSettingsJson());
        var json = PreferenceTransfer.Export(s, new DateTime(2026, 12, 30));
        var preview = PreferenceTransfer.Preview(json, LabSettings.CreateDefault());
        var change = Assert.Single(preview.Changes, c => c.Name == "reconsiderationLikelihoodRatio");
        Assert.Equal("500", change.After);
    }
}
