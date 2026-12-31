using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 evidence foundations (docs/IMPROVEMENT_CANDIDATES_3.md items 2, 3, 4, 5, 9, 18, 20, 21
/// and 22): rule-out quality and strength, the same donor counted once, zygosity from the Rh
/// phenotype and the shared variable-expression list, weak batches, the identification rule
/// method, the continuous Fisher term and the pattern on unexplained cells, the patient phenotype
/// in the score, and the one prevalence prior. Small hand-built panels, no study data.
/// </summary>
public class EvidenceFoundationsTests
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

    private static PanelRun Run(int runId, CellTreatment cell = CellTreatment.None, string created = "2026-12-01 10:00", int panelId = PanelId) =>
        new() { RunId = runId, PanelId = panelId, SpecimenId = "HAND", CellTreatment = cell, CreatedDate = created };

    private static AnalysisContext Context(List<PanelCell> cells, List<PanelRun> runs, List<Reaction> reactions,
        LabSettings? settings = null, List<Rule>? rules = null)
    {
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

    /// <summary>Anti-K picture: K+k- cells 1-3 react; K- cells 4-9 do not; cell 10 K+k- is nonreactive only when asked.</summary>
    private static (List<PanelCell> Cells, List<Reaction> Reactions) AntiK(int reactiveK = 3, int negatives = 6)
    {
        var cells = new List<PanelCell>();
        var reactions = new List<Reaction>();
        for (int i = 1; i <= reactiveK; i++)
        {
            cells.Add(Cell(i.ToString(), ("K", "+"), ("e", "+")));
            reactions.Add(Rx(10, i.ToString(), "2+"));
        }
        for (int i = reactiveK + 1; i <= reactiveK + negatives; i++)
        {
            cells.Add(Cell(i.ToString(), ("k", "+"), ("e", "+")));
            reactions.Add(Rx(10, i.ToString(), "0"));
        }
        return (cells, reactions);
    }

    // ── #5 Zygosity from the Rh phenotype, ++ with an untyped partner ────────

    [Theory]
    [InlineData("R1R1", "C", 2)]
    [InlineData("R1R1", "c", 0)]
    [InlineData("R1R1", "e", 2)]
    [InlineData("R1wR1", "C", 2)]
    [InlineData("R2R2", "E", 2)]
    [InlineData("R1R2", "E", 1)]
    [InlineData("r'r", "C", 1)]
    [InlineData("r\"r", "E", 1)]
    [InlineData("R0V r", "c", 2)]
    [InlineData("rr", "e", 2)]
    [InlineData("Rzr", "C", 1)]
    public void RhHaplotypes_ReadTheDoseOfCcEe(string phenotype, string antigen, int dose)
    {
        Assert.Equal(dose, RhHaplotypes.Dose(phenotype, antigen));
    }

    [Theory]
    [InlineData("")]
    [InlineData("R1")]
    [InlineData("R1R1R2")]
    [InlineData("D+C+")]
    public void RhHaplotypes_UnreadablePhenotype_IsUnknown(string phenotype)
    {
        Assert.Null(RhHaplotypes.Dose(phenotype, "C"));
        Assert.Null(RhHaplotypes.Dose("R1R1", "K"));
    }

    [Fact]
    public void PanelCell_RhPhenotypeSettlesZygosity_WhenThePartnerIsNotTyped()
    {
        var cell = new PanelCell { CellNumber = "1", RhPhenotype = "R1R1" };
        cell.Antigens["C"] = "+";
        cell.Antigens["e"] = "+";
        Assert.True(cell.IsHomozygousFor("C"));
        Assert.Equal(CellZygosity.Homozygous, cell.Zygosity("C"));
        // A typed partner still wins over the phenotype.
        cell.Antigens["c"] = "+";
        Assert.False(cell.IsHomozygousFor("C"));
        Assert.Equal(CellZygosity.Heterozygous, cell.Zygosity("C"));

        var r1r = new PanelCell { CellNumber = "2", RhPhenotype = "R1r" };
        r1r.Antigens["C"] = "+";
        Assert.False(r1r.IsHomozygousFor("C"));
        Assert.Equal(CellZygosity.Heterozygous, r1r.Zygosity("C"));

        var noPhenotype = new PanelCell { CellNumber = "3" };
        noPhenotype.Antigens["C"] = "+";
        Assert.Equal(CellZygosity.PositiveUnknown, noPhenotype.Zygosity("C"));
    }

    [Fact]
    public void PanelCell_DoublePlus_IsHomozygous_WithAnUntypedPartner_UnlessThePartnerIsTypedPositive()
    {
        var cell = new PanelCell { CellNumber = "1" };
        cell.Antigens["Jka"] = "++";
        Assert.True(cell.IsHomozygousFor("Jka"));
        Assert.Equal(CellZygosity.Homozygous, cell.Zygosity("Jka"));
        cell.Antigens["Jkb"] = "+";
        Assert.False(cell.IsHomozygousFor("Jka"));
        Assert.Equal(CellZygosity.PositiveNoDosage, new PanelCell { Antigens = { ["D"] = "+" } }.Zygosity("D"));
    }

    [Fact]
    public void RhPhenotypeHomozygousCell_CountsAsARuleout_WhenThePartnerIsNotTyped()
    {
        // c is not typed on the cell, so only the phenotype says it is C homozygous.
        var cell = new PanelCell { PanelId = PanelId, CellNumber = "1", RhPhenotype = "R1R1" };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        cell.Antigens.Remove("c");
        cell.Antigens["C"] = "+";
        cell.Antigens["e"] = "+";
        var context = Context(new List<PanelCell> { cell }, new List<PanelRun> { Run(10) }, new List<Reaction> { Rx(10, "1", "0") });
        new RuleoutStage().Execute(context);
        Assert.Equal(1, context.ObservedRuleouts["anti-C"]);
        Assert.True(Assert.Single(context.DetailedRuleouts["anti-C"]).IsHomozygous);
    }

    [Fact]
    public void VariableExpression_IsOneSharedList()
    {
        Assert.Equal(new[] { "Lea", "Leb", "P1", "Xga" }, AntigenExpression.VariableExpressionAntigens.OrderBy(a => a, StringComparer.Ordinal));
        Assert.True(AntigenExpression.IsVariable("Lea"));
        Assert.False(AntigenExpression.IsVariable("K"));
        // The stages no longer keep their own copies.
        var root = SourceRoot();
        foreach (var file in new[] { "IdentificationRuleStage.cs", "MultipleAntibodySolverStage.cs" })
        {
            var text = File.ReadAllText(Path.Combine(root, "Services", "Analysis", file));
            Assert.DoesNotContain("\"P1\", \"Xga\"", text);
        }
    }

    [Fact]
    public void IdentificationRule_NonreactiveLeaCell_IsNotAConflict()
    {
        // Lea is of variable expression: a nonreactive Le(a+b-) cell does not stop anti-Lea meeting the rule.
        var cells = new List<PanelCell>();
        var reactions = new List<Reaction>();
        for (int i = 1; i <= 6; i++) { cells.Add(Cell(i.ToString(), ("Lea", "+"))); reactions.Add(Rx(10, i.ToString(), i == 6 ? "0" : "2+")); }
        for (int i = 7; i <= 12; i++) { cells.Add(Cell(i.ToString(), ("Leb", "+"))); reactions.Add(Rx(10, i.ToString(), "0")); }
        // Two rule-out cells needed, so the one nonreactive Le(a+) cell leaves anti-Lea a suspect: a ruled-out
        // antibody is not suspected by its score alone (round 3 #1).
        var settings = LabSettings.CreateDefault();
        settings.DefaultMinRuleoutCount = 2;
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions, settings);
        RunScoring(context);
        var st = context.SuspectedStatistics["anti-Lea"];
        Assert.Empty(st.ConflictingCells);
        Assert.True(st.MeetsIdentificationRule);
    }

    // ── #4 Same donor once ─────────────────────────────────────────────────

    [Fact]
    public void SameCellInTwoRuns_IsOneRuleout()
    {
        var cells = new List<PanelCell> { Cell("1", ("K", "+")), Cell("2", ("K", "+")) };
        var runs = new List<PanelRun> { Run(10), Run(11, CellTreatment.Ficin) };
        var reactions = new List<Reaction> { Rx(10, "1", "0"), Rx(11, "1", "0"), Rx(10, "2", "0") };
        var context = Context(cells, runs, reactions);
        new RuleoutStage().Execute(context);
        // Cell 1 nonreactive untreated and with ficin: one donor. Cell 2: another.
        Assert.Equal(2, context.ObservedRuleouts["anti-K"]);
        Assert.Equal(3, context.DetailedRuleouts["anti-K"].Count);
        var ev = context.RuleoutEvaluations.Single(e => e.Antibody == "anti-K");
        Assert.Equal(2, ev.HomozygousCount);
    }

    [Fact]
    public void DonorIdentity_MergesSameLotAndDonorId_NotDifferentLots()
    {
        var a = new PanelCell { CellNumber = "3" };
        Assert.Equal(DonorIdentity.Key(1, "LOT-9", a), DonorIdentity.Key(2, "LOT-9", a));
        Assert.NotEqual(DonorIdentity.Key(1, "LOT-9", a), DonorIdentity.Key(2, "LOT-10", a));
        Assert.NotEqual(DonorIdentity.Key(1, null, a), DonorIdentity.Key(2, null, a));
        Assert.Equal(DonorIdentity.Key(1, "A", new PanelCell { CellNumber = "1", DonorId = "D77" }),
                     DonorIdentity.Key(2, "B", new PanelCell { CellNumber = "8", DonorId = "D77" }));
    }

    [Fact]
    public void DonorTally_CountsEachDonorOnceAtItsBestWeight()
    {
        var t = new DonorIdentity.Tally();
        t.Add("d1", 0, 1.0);
        t.Add("d1", 0, 0.7);   // same donor reactive again in an enzyme run
        t.Add("d2", 0, 1.0);
        t.Add("d2", 1, 1.0);   // runs disagree: split
        Assert.Equal(1.5, t.Group(0), 6);
        Assert.Equal(0.5, t.Group(1), 6);
        Assert.Equal(2, t.Donors(0));
    }

    [Fact]
    public void SameDonorInTwoRuns_CountsOnceInTheScoreTable()
    {
        var (cells, reactions) = AntiK();
        var single = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        new RuleoutStage().Execute(single);
        new CandidateScoringStage().Execute(single);

        var repeated = reactions.Concat(reactions.Select(r => new Reaction
        {
            RunId = 11, PanelId = r.PanelId, CellNumber = r.CellNumber, IS = r.IS, C37 = r.C37, AHG = r.AHG, CC = r.CC,
        })).ToList();
        var twice = Context(cells, new List<PanelRun> { Run(10), Run(11) }, repeated);
        new RuleoutStage().Execute(twice);
        new CandidateScoringStage().Execute(twice);

        Assert.Equal(single.SuspectedStatistics["anti-K"].FisherPValue, twice.SuspectedStatistics["anti-K"].FisherPValue);
        Assert.Equal(3, twice.SuspectedStatistics["anti-K"].PositiveAgPositiveCount);
        Assert.Equal(single.ObservedRuleouts["anti-k"], twice.ObservedRuleouts["anti-k"]);
    }

    // ── #2 Rule-out quality, #3 strength ───────────────────────────────────

    [Fact]
    public void FailedCheckCell_StillCounts_ButOnlyAsProbablyExcluded()
    {
        var cells = new List<PanelCell> { Cell("1", ("K", "+")), Cell("2", ("K", "+")), Cell("3", ("k", "+")) };
        var reactions = new List<Reaction> { Rx(10, "1", "0", cc: "0"), Rx(10, "2", "0"), Rx(10, "3", "0") };
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        new RuleoutStage().Execute(context);

        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        var ev = context.RuleoutEvaluations.Single(e => e.Antibody == "anti-K");
        var cell1 = context.DetailedRuleouts["anti-K"].Single(d => d.CellNumber == "1");
        Assert.Equal(RuleoutQuality.Reduced, cell1.Quality);
        Assert.Contains("check cell did not react", cell1.QualityReasons.Single());
        Assert.Equal(RuleoutQuality.Good, context.DetailedRuleouts["anti-K"].Single(d => d.CellNumber == "2").Quality);
        Assert.Equal(1, ev.StrongCellCount);
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-K"));
        Assert.Contains("check cell did not react", ev.StrengthReason);
        Assert.Empty(ev.InvalidCells);
        var row = AnalysisRowMapper.DetailRowsFor(new AnalysisResult { DetailedRuleouts = context.DetailedRuleouts, RuleoutEvaluations = context.RuleoutEvaluations }, "anti-K");
        Assert.StartsWith("Yes (reduced: the check cell", row.Single(r => r.CellNumber == "1").Counted);
    }

    [Fact]
    public void Strength_TwoGoodHomozygousCells_IsExcluded_OneIsProbably()
    {
        var cells = new List<PanelCell> { Cell("1", ("K", "+")), Cell("2", ("K", "+")), Cell("3", ("Jka", "+")) };
        var reactions = new List<Reaction> { Rx(10, "1", "0"), Rx(10, "2", "0"), Rx(10, "3", "0") };
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        new RuleoutStage().Execute(context);

        Assert.Equal(RuleoutStrength.Excluded, context.RuleoutStrengthOf("anti-K"));
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-Jka"));
        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        var jka = context.RuleoutEvaluations.Single(e => e.Antibody == "anti-Jka");
        Assert.Contains("Probably excluded only", jka.Explanation);
        Assert.Equal(RuleoutStrength.NotExcluded, context.RuleoutStrengthOf("anti-E"));

        var lenient = LabSettings.CreateDefault();
        lenient.RuleoutExcludedCellCount = 1;
        var second = Context(cells, new List<PanelRun> { Run(10) }, reactions, lenient);
        new RuleoutStage().Execute(second);
        Assert.Equal(RuleoutStrength.Excluded, second.RuleoutStrengthOf("anti-Jka"));
    }

    [Fact]
    public void Strength_HeterozygousAndVariableCells_AreProbablyExcluded()
    {
        var cells = new List<PanelCell>
        {
            Cell("1", ("Jka", "+"), ("Jkb", "+")), Cell("2", ("Jka", "+"), ("Jkb", "+")),
            Cell("3", ("Lea", "+")), Cell("4", ("Lea", "+")),
        };
        var reactions = cells.Select(c => Rx(10, c.CellNumber, "0")).ToList();
        var rules = new List<Rule> { new() { Antibody = "anti-Jka", MinRuleoutCount = 1, HeterozygousOk = true } };
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions, rules: rules);
        new RuleoutStage().Execute(context);

        Assert.True(context.RuledOut.ContainsKey("anti-Jka"));
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-Jka"));
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-Lea"));
        Assert.Contains("variable expression", context.RuleoutEvaluations.Single(e => e.Antibody == "anti-Lea").StrengthReason);
    }

    [Fact]
    public void ExpiredReagent_ReducesQuality()
    {
        var cells = new List<PanelCell> { Cell("1", ("K", "+")), Cell("2", ("K", "+")) };
        var reactions = new List<Reaction> { Rx(10, "1", "0"), Rx(10, "2", "0") };
        var context = Context(cells, new List<PanelRun> { Run(10, created: "2026-12-20 09:00") }, reactions);
        context.AddPanelInfo(new Panel { PanelId = PanelId, Name = "Hand panel", ExpirationDate = "2026-12-10" });
        new RuleoutStage().Execute(context);

        Assert.True(context.RuledOut.ContainsKey("anti-K"));
        Assert.All(context.DetailedRuleouts["anti-K"], d => Assert.Equal(RuleoutQuality.Reduced, d.Quality));
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-K"));
        Assert.Contains("expiry", context.RuleoutEvaluations.Single(e => e.Antibody == "anti-K").StrengthReason);
    }

    [Fact]
    public void TubeOnlyRuleout_IsWeaker_WhenTheAntibodyReactsOnlyByPeg()
    {
        // K+ cells 1-2 react only in PEG; cells 3-4 (K+k-) were read by tube AHG only and are nonreactive.
        var cells = new List<PanelCell> { Cell("1", ("K", "+")), Cell("2", ("K", "+")), Cell("3", ("K", "+")), Cell("4", ("K", "+")), Cell("5", ("k", "+")) };
        var peg1 = Rx(10, "1", "0"); peg1.CC = "2+"; peg1.ExtraPhases["PEG"] = "2+";
        var peg2 = Rx(10, "2", "0"); peg2.CC = "2+"; peg2.ExtraPhases["PEG"] = "2+";
        var reactions = new List<Reaction> { peg1, peg2, Rx(11, "3", "0"), Rx(11, "4", "0"), Rx(11, "5", "0") };
        var context = Context(cells, new List<PanelRun> { Run(10), Run(11) }, reactions);
        new RuleoutStage().Execute(context);

        var tube = context.DetailedRuleouts["anti-K"].Where(d => d.RunId == 11).ToList();
        Assert.Equal(2, tube.Count);
        Assert.All(tube, d => Assert.Equal(RuleoutQuality.Reduced, d.Quality));
        Assert.Contains("PEG", tube[0].QualityReasons.Single());
        Assert.Equal(RuleoutStrength.ProbablyExcluded, context.RuleoutStrengthOf("anti-K"));
    }

    [Fact]
    public void RuleoutRow_ShowsStrength_AndOldResultsReadAsExcluded()
    {
        var old = new RuleoutEvaluation { Antibody = "anti-K", MeetsCriteria = true, ObservedCount = 2, RequiredCount = 1 };
        Assert.Equal("Excluded", RuleoutRow.From(old).Strength);
        var probably = new RuleoutEvaluation { Antibody = "anti-Jka", MeetsCriteria = true, Strength = RuleoutStrength.ProbablyExcluded };
        var row = RuleoutRow.From(probably);
        Assert.Equal("Probably excluded", row.Strength);
        Assert.True(row.IsProbablyExcluded);
        var result = new AnalysisResult { RuleoutEvaluations = { old, probably } };
        Assert.Equal(RuleoutStrength.ProbablyExcluded, result.RuleoutStrengthOf("anti-Jka"));
        Assert.Equal(RuleoutStrength.Excluded, result.RuleoutStrengthOf("anti-K"));
        Assert.Equal(RuleoutStrength.NotExcluded, result.RuleoutStrengthOf("anti-k"));
        // Old JSON without the new fields still loads.
        var json = "{\"Antibody\":\"anti-E\",\"MeetsCriteria\":true,\"Cells\":[{\"CellNumber\":\"1\"}]}";
        var loaded = System.Text.Json.JsonSerializer.Deserialize<RuleoutEvaluation>(json)!;
        Assert.Null(loaded.Strength);
        Assert.Equal(RuleoutStrength.Excluded, RuleoutStrengthText.Of(loaded));
        Assert.Equal(RuleoutQuality.Good, loaded.Cells[0].Quality);
    }

    [Fact]
    public void NotExcludedList_NamesFragileClinicallySignificantExclusions()
    {
        var result = new AnalysisResult
        {
            RuledOut = { ["anti-Jka"] = 1 },
            RuleoutEvaluations =
            {
                new RuleoutEvaluation { Antibody = "anti-Jka", MeetsCriteria = true, Strength = RuleoutStrength.ProbablyExcluded, StrongCellCount = 0 },
            },
        };
        var needs = AdditionalTestingNeeds.Compute(result, LabSettings.CreateDefault());
        Assert.Contains(needs, n => n.StartsWith("Probably excluded only", StringComparison.Ordinal) && n.Contains("anti-Jka"));
    }

    // ── #9 Weak batch ──────────────────────────────────────────────────────

    private static AnalysisContext WeakJka(string mode, string grade = "w+")
    {
        var cells = new List<PanelCell>
        {
            Cell("1", ("Jka", "+")), Cell("2", ("Jka", "+")), Cell("3", ("Jka", "+")),
            Cell("4", ("Jka", "+"), ("Jkb", "+")), Cell("5", ("Jkb", "+")), Cell("6", ("Jkb", "+")),
        };
        var reactions = new List<Reaction>
        {
            Rx(10, "1", grade), Rx(10, "2", grade), Rx(10, "3", grade), Rx(10, "4", "0"), Rx(10, "5", "0"), Rx(10, "6", "0"),
        };
        var settings = LabSettings.CreateDefault();
        settings.WeakBatchMode = mode;
        var rules = new List<Rule> { new() { Antibody = "anti-Jka", MinRuleoutCount = 1, HeterozygousOk = true } };
        return Context(cells, new List<PanelRun> { Run(10) }, reactions, settings, rules);
    }

    [Fact]
    public void WeakBatch_HeterozygousCellsDoNotRuleOut()
    {
        var weak = WeakJka("Auto");
        new RuleoutStage().Execute(weak);
        Assert.True(weak.WeakReactivity!.IsWeak);
        Assert.False(weak.RuledOut.ContainsKey("anti-Jka"));
        Assert.Contains("Weak reactivity", weak.RuleoutEvaluations.Single(e => e.Antibody == "anti-Jka").Explanation);

        var off = WeakJka("Off");
        new RuleoutStage().Execute(off);
        Assert.False(off.WeakReactivity!.IsWeak);
        Assert.True(off.RuledOut.ContainsKey("anti-Jka"));

        var strong = WeakJka("Auto", grade: "3+");
        new RuleoutStage().Execute(strong);
        Assert.False(strong.WeakReactivity!.IsWeak);

        var on = WeakJka("On", grade: "3+");
        new RuleoutStage().Execute(on);
        Assert.True(on.WeakReactivity!.IsWeak);
    }

    [Fact]
    public void WeakBatch_RaisesTheHeterozygousFalseNegativeRate()
    {
        var weak = WeakJka("Auto");
        new RuleoutStage().Execute(weak);
        Assert.Equal(0.5, LikelihoodScoringStage.ErrorModelFor(weak).HeterozygousFalseNegative, 6);
        var off = WeakJka("Off");
        new RuleoutStage().Execute(off);
        Assert.Equal(0.2, LikelihoodScoringStage.ErrorModelFor(off).HeterozygousFalseNegative, 6);
    }

    // ── #18 Identification rule method ─────────────────────────────────────

    private static void RunScoring(AnalysisContext context)
    {
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);
        new IdentificationRuleStage().Execute(context);
    }

    [Theory]
    [InlineData("3+3", false)]
    [InlineData("Fisher", true)]
    [InlineData("Either", true)]
    public void TwoReactiveKCells_WithNineNegatives_MeetTheFisherRule(string mode, bool meets)
    {
        var (cells, reactions) = AntiK(reactiveK: 2, negatives: 9);
        var settings = LabSettings.CreateDefault();
        settings.IdentificationRuleMode = mode;
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions, settings);
        RunScoring(context);
        var st = context.SuspectedStatistics["anti-K"];
        Assert.Equal(0.018, st.IdentificationPValue!.Value, 3);
        Assert.Equal(meets, st.MeetsIdentificationRule);
        Assert.Equal(meets ? "fisher" : "", st.RuleMetBy);
        if (meets)
        {
            Assert.StartsWith("Meets Fisher p ≤ 0.05", st.IdentificationStatus);
            Assert.StartsWith("Meets Fisher", LikelihoodScoringStage.CheckRule(st).Status);
        }
    }

    [Fact]
    public void FisherRule_NeedsTwoReactiveCells()
    {
        var settings = LabSettings.CreateDefault();
        settings.IdentificationRuleMode = "Fisher";
        Assert.Equal("", AnalysisRules.IdentificationRuleMetBy(settings, 1, 30, 0.03));
        Assert.Equal("fisher", AnalysisRules.IdentificationRuleMetBy(settings, 2, 9, 0.018));
        Assert.Equal("", AnalysisRules.IdentificationRuleMetBy(settings, 3, 3, 0.05 + 1e-9));
        settings.IdentificationRuleMode = "Either";
        Assert.Equal("cells", AnalysisRules.IdentificationRuleMetBy(settings, 3, 3, 0.05));
        settings.IdentificationRuleMode = "3+3";
        Assert.Equal("", AnalysisRules.IdentificationRuleMetBy(settings, 2, 9, 0.018));
        Assert.Equal("cells", AnalysisRules.IdentificationRuleMetBy(settings, 3, 3, null));
    }

    [Fact]
    public void FisherRule_StillStopsOnAConflictingCell()
    {
        var (cells, reactions) = AntiK(reactiveK: 3, negatives: 9);
        cells.Add(Cell("13", ("K", "+")));
        reactions.Add(Rx(10, "13", "0"));
        var settings = LabSettings.CreateDefault();
        settings.IdentificationRuleMode = "Either";
        settings.DefaultMinRuleoutCount = 2; // keeps anti-K a suspect despite its one nonreactive K+ cell
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions, settings);
        RunScoring(context);
        Assert.False(context.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
    }

    // ── #20 Continuous Fisher term, pattern on unexplained cells ───────────

    [Fact]
    public void FisherComponent_IsContinuous()
    {
        Assert.Equal(1.0, AnalysisRules.FisherComponent(0), 6);
        Assert.Equal(0.99, AnalysisRules.FisherComponent(0.01), 6);
        Assert.Equal(0.60, AnalysisRules.FisherComponent(0.40), 6);
        // No jump at p = 0.5: just below and at it give the same, falling to 0 at p = 0.6.
        Assert.Equal(AnalysisRules.FisherComponent(0.4999999), AnalysisRules.FisherComponent(0.5), 4);
        Assert.Equal(0.25, AnalysisRules.FisherComponent(0.55), 6);
        Assert.Equal(0.0, AnalysisRules.FisherComponent(0.6), 6);
        Assert.Equal(0.0, AnalysisRules.FisherComponent(0.9), 6);
    }

    [Fact]
    public void Pattern_IgnoresReactionsAnotherSuspectExplains()
    {
        // Anti-E (cells 1-4) and anti-K (cells 5-6 K+E-): the E+K- reactive cells are anti-E's and
        // the K+E- ones anti-K's, so each pattern term is computed without the other's cells.
        var cells = new List<PanelCell>
        {
            Cell("1", ("E", "+"), ("k", "+")), Cell("2", ("E", "+"), ("k", "+")), Cell("3", ("E", "+"), ("k", "+")), Cell("4", ("E", "+"), ("k", "+")),
            Cell("5", ("K", "+"), ("e", "+")), Cell("6", ("K", "+"), ("e", "+")),
            Cell("7", ("e", "+"), ("k", "+")), Cell("8", ("e", "+"), ("k", "+")), Cell("9", ("e", "+"), ("k", "+")), Cell("10", ("e", "+"), ("k", "+")),
        };
        var reactions = cells.Select(c => Rx(10, c.CellNumber, int.Parse(c.CellNumber) <= 6 ? "2+" : "0")).ToList();
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);
        Assert.Equal(1.0, context.SuspectedStatistics["anti-K"].PatternScore, 6);
        Assert.Equal(1.0, context.SuspectedStatistics["anti-E"].PatternScore, 6);
        Assert.True(context.Suspected["anti-E"] > context.Suspected["anti-K"]);
    }

    [Fact]
    public void Pattern_KeepsTheWholePanel_ForAnAntigenWithNoReactiveCellOfItsOwn()
    {
        // Anti-K: every reactive cell is K+; E is on two of them only. Anti-E has no reactive cell that
        // anti-K does not explain, so its pattern stays 2 of 5: anti-K's reactions still count against it.
        var cells = new List<PanelCell>
        {
            Cell("1", ("K", "+"), ("E", "+")), Cell("2", ("K", "+"), ("E", "+")), Cell("3", ("K", "+"), ("e", "+")),
            Cell("4", ("K", "+"), ("e", "+")), Cell("5", ("K", "+"), ("e", "+")),
            Cell("6", ("k", "+"), ("e", "+")), Cell("7", ("k", "+"), ("e", "+")), Cell("8", ("k", "+"), ("e", "+")),
        };
        var reactions = cells.Select(c => Rx(10, c.CellNumber, int.Parse(c.CellNumber) <= 5 ? "2+" : "0")).ToList();
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);
        Assert.True(context.Suspected.ContainsKey("anti-K"));
        Assert.Equal(0.4, context.SuspectedStatistics["anti-E"].PatternScore, 6);
        Assert.True(context.Suspected["anti-K"] > context.Suspected["anti-E"] + 0.3);
    }

    // ── #21 Patient phenotype in the score ─────────────────────────────────

    [Fact]
    public void PatientPhenotype_SupportsNegative_MarksDownPositive_NotBelowTheThreshold()
    {
        var typing = PatientTypingParser.Parse("E- K+", null, null);
        double score = 0.90;
        var support = PatientPhenotypeEvidence.Apply(typing, "anti-E", "E", ref score, 0.5, false)!;
        Assert.Equal(0.91, score, 6);
        Assert.Contains("Consistent with the patient phenotype", support.Explanation);

        score = 0.90;
        var against = PatientPhenotypeEvidence.Apply(typing, "anti-K", "K", ref score, 0.5, true)!;
        Assert.Equal(0.65, score, 6);
        Assert.Equal(-0.25, against.ScoreAdjustment, 6);
        Assert.Contains("autoantibody", against.Explanation);
        Assert.Contains("variant", against.Explanation);
        Assert.Contains("typing error", against.Explanation);

        score = 0.60;
        PatientPhenotypeEvidence.Apply(typing, "anti-K", "K", ref score, 0.5, false);
        Assert.Equal(0.51, score, 6);

        score = 0.90;
        Assert.Null(PatientPhenotypeEvidence.Apply(typing, "anti-Fya", "Fya", ref score, 0.5, false));
        Assert.Equal(0.90, score, 6);
    }

    [Fact]
    public void PatientPhenotype_IsIgnored_WhenTheTypingIsUnreliable()
    {
        var transfused = new TransfusionAssessment { PhenotypeUnreliable = true, Explanation = "recent transfusion." };
        var typing = PatientTypingParser.Parse("K+", null, null, transfusion: transfused);
        double score = 0.9;
        Assert.Null(PatientPhenotypeEvidence.Apply(typing, "anti-K", "K", ref score, 0.5, false));
        Assert.Equal(0.9, score, 6);
    }

    [Fact]
    public void PatientPhenotype_SeparatesHighIncidenceTies()
    {
        // Cells 1-4 are Lu(b+) k+ and react; cells 5-8 are Lu(b-) k- and do not. Anti-Lub and anti-k
        // tie on the cells; the patient types Lu(b-), which supports anti-Lub only.
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("HI-1", "plasma", null, phenotype: "Lu(a+b-)");
        var panelId = iso.Db.AddPanel("P", "L", "V", 8, null, false, startTypedNegative: true);
        iso.Db.LinkSpecimenPanel("HI-1", panelId);
        var cells = iso.Db.GetPanelCells(panelId).Where(c => c.CellNumber != "AC").ToList();
        var run = iso.Db.GetOrCreateDefaultRun("HI-1", panelId);
        foreach (var c in cells)
        {
            bool positive = int.Parse(c.CellNumber) <= 4;
            iso.Db.UpdatePanelCellAntigen(c.Id, "Lub", positive ? "+" : "-");
            iso.Db.UpdatePanelCellAntigen(c.Id, "k", positive ? "+" : "-");
            iso.Db.UpdatePanelCellAntigen(c.Id, "K", positive ? "-" : "+");
            iso.Db.UpdatePanelCellAntigen(c.Id, "Lua", positive ? "-" : "+");
            iso.Db.SaveReaction(run, c.CellNumber, "0", "0", positive ? "2+" : "0", positive ? "NT" : "2+");
        }
        var result = iso.Analyzer.AnalyzeSpecimen("HI-1", updateDb: false);
        Assert.True(result.Suspected.ContainsKey("anti-Lub"), string.Join(", ", result.Suspected.Keys));
        Assert.True(result.Suspected["anti-Lub"] > result.Suspected.GetValueOrDefault("anti-k"));
        var ev = result.PhenotypeEvidence["anti-Lub"];
        Assert.Equal("-", ev.PatientValue);
        Assert.Contains("Consistent with the patient phenotype", ev.Explanation);
    }

    // ── #22 One prevalence prior ───────────────────────────────────────────

    [Fact]
    public void PrevalenceModel_ReproducesTheSolversFrequencyClasses()
    {
        var model = AntibodyPrevalenceModel.For(LabSettings.CreateDefault());
        foreach (var ag in new[] { "D", "C", "c", "E", "K", "Fya", "Jka", "M", "Lea" })
            Assert.Equal(AntibodyFrequency.Common, model.FrequencyOf("anti-" + ag));
        foreach (var ag in new[] { "e", "S", "s", "Jkb", "Fyb", "Leb", "N", "P1", "Cw", "Kpa" })
            Assert.Equal(AntibodyFrequency.LessCommon, model.FrequencyOf("anti-" + ag));
        foreach (var ag in new[] { "k", "Lua", "Kpb", "Jsa", "Jsb", "Lub", "f", "V", "Xga" })
            Assert.Equal(AntibodyFrequency.Rare, model.FrequencyOf("anti-" + ag));
        Assert.Equal(0.0, model.SolverCost("anti-E"));
        Assert.Equal(0.15, model.SolverCost("anti-Kpa"));
        Assert.Equal(0.35, model.SolverCost("anti-k"));
    }

    [Fact]
    public void PrevalenceModel_LabOverridesReplaceTheTable_ForSolverAndLikelihood()
    {
        var settings = LabSettings.CreateDefault();
        settings.AntibodyPriorOverrides = "anti-Kpa = 0.08; anti-k=0.01";
        var model = AntibodyPrevalenceModel.For(settings);
        Assert.Equal((0.08, "lab"), model.PriorFor("anti-Kpa"));
        Assert.Equal(AntibodyFrequency.Common, model.FrequencyOf("anti-Kpa"));
        Assert.Equal(AntibodyFrequency.LessCommon, model.FrequencyOf("anti-k"));
        Assert.Equal((0.25, "table"), model.PriorFor("anti-E"));
        Assert.Equal("default", model.PriorFor("anti-Doa").Source);
        // Case matters: the override for anti-k does not touch anti-K.
        Assert.Equal(0.20, model.PriorFor("anti-K").Prior);
    }

    [Theory]
    [InlineData("anti-Q=0.1")]
    [InlineData("anti-K=1.5")]
    [InlineData("anti-K")]
    [InlineData("anti-K=abc")]
    public void PrevalenceOverrides_RefuseInvalidEntries(string text)
    {
        Assert.False(AntibodyPrevalenceModel.TryParseOverrides(text, out _, out var problem));
        Assert.False(string.IsNullOrEmpty(problem));
    }

    [Fact]
    public void Settings_NewEvidenceSettings_ClampCloneTransferAndSnapshot()
    {
        var s = LabSettings.CreateDefault();
        // The default is "Either", chosen by the laboratory owner (2026-12-30).
        Assert.Equal("Either", s.IdentificationRuleMode);
        Assert.Equal(2, s.RuleoutExcludedCellCount);
        Assert.Equal("Auto", s.WeakBatchMode);
        Assert.Equal(50, s.WeakBatchHeterozygousFalseNegativePercent);
        // "Either" differs from the method before round 3, so it is recorded and older analyses show as changed.
        Assert.Contains("\"IdentificationRuleMode\":\"Either\"", s.ClinicalSettingsJson());
        // With the classic method the recorded settings are those before round 3.
        var classic = LabSettings.CreateDefault();
        classic.IdentificationRuleMode = "3+3";
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(classic.ClinicalSnapshot()), classic.ClinicalSettingsJson());

        s.IdentificationRuleMode = "bogus";
        s.RuleoutExcludedCellCount = 9;
        s.WeakBatchMode = "Sometimes";
        s.WeakBatchHeterozygousFalseNegativePercent = 99;
        s.AntibodyPriorOverrides = "anti-K=0.3; anti-Q=0.2";
        s.Clamp();
        Assert.Equal("Either", s.IdentificationRuleMode);
        Assert.Equal(5, s.RuleoutExcludedCellCount);
        Assert.Equal("Auto", s.WeakBatchMode);
        Assert.Equal(80, s.WeakBatchHeterozygousFalseNegativePercent);
        Assert.Equal("anti-K=0.3", s.AntibodyPriorOverrides);

        s.IdentificationRuleMode = "Fisher";
        var copy = s.Clone();
        Assert.Equal("Fisher", copy.IdentificationRuleMode);
        Assert.Equal("anti-K=0.3", copy.AntibodyPriorOverrides);
        Assert.Contains("\"IdentificationRuleMode\":\"Fisher\"", s.ClinicalSettingsJson());
        Assert.Contains("\"AntibodyPriorOverrides\":\"anti-K=0.3\"", s.ClinicalSettingsJson());
        Assert.Contains("\"IdentificationRuleMode\":\"Fisher\"", AnalysisRuleTrace.Serialize(Array.Empty<Rule>(), s));
        Assert.Contains("Fisher", AnalysisRuleTrace.Explain(Array.Empty<Rule>(), s));

        var json = PreferenceTransfer.Export(s, new DateTime(2026, 12, 30));
        var preview = PreferenceTransfer.Preview(json, LabSettings.CreateDefault());
        var names = preview.Changes.Select(c => c.Name).ToList();
        Assert.Contains("identificationRuleMode", names);
        Assert.Contains("ruleoutExcludedCellCount", names);
        Assert.Contains("weakBatchHeterozygousFalseNegativePercent", names);
        Assert.Contains("antibodyPriorOverrides", names);
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "HemoIQ");
    }
}
