using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 follow-up (study batch B10 and the safety review): the solver's set choice and ranking, and
/// absent antibodies that looked identified.
/// <list type="bullet">
/// <item>Phase plausibility: a cold-reacting antibody explaining AHG-only reactions (anti-N in B10-01 and
/// B10-06), or an IgG antibody explaining IS-only reactions, costs the set.</item>
/// <item>Variable-expression antigens (Lewis, P1): nonreactive antigen-positive cells are counted and listed as
/// conflicts, and many of them cost a full conflict (anti-Leb in B10-04).</item>
/// <item>Compound Rh antigens: anti-e is chosen over anti-f beside anti-C (B10-14).</item>
/// <item>Passengers outside the set with no reactive cell of their own are "not separately demonstrated" even
/// when none of their own cells was tested (anti-f beside anti-c, anti-K beside a ruled-out member).</item>
/// </list>
/// Hand-built panels, for the lab's N of 1 and 3 where the identification rule is involved.
/// </summary>
public class SolverPlausibilityTests
{
    private const int PanelId = 1;

    private static PanelCell Cell(string[] typed, string number, params string[] positive)
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in typed) cell.Antigens[ag] = "-";
        foreach (var ag in positive) cell.Antigens[ag] = "+";
        return cell;
    }

    private static Reaction Rx(string cell, string @is, string ahg) => new()
    {
        RunId = 10, PanelId = PanelId, CellNumber = cell,
        IS = @is, C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext Context(string[] typed, List<PanelCell> cells, List<Reaction> reactions, LabSettings settings)
    {
        var run = new PanelRun { RunId = 10, PanelId = PanelId, SpecimenId = "HAND-BUILT" };
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: settings)
        {
            Reactions = reactions,
            Runs = new List<PanelRun> { run },
            Contexts = new Dictionary<int, RunContext> { [10] = new RunContext(run, typedAntigens: typed) },
            Antigens = typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        return context;
    }

    private static AnalysisContext Solve(AnalysisContext context)
    {
        AnalysisPipeline.Run(context, new IAnalysisStage[]
        {
            new AdsorptionPairingStage(), new RuleoutStage(), new CandidateScoringStage(), new ResidualAntibodyStage(),
            new MultipleAntibodySolverStage(), new IdentificationRuleStage(),
        });
        return context;
    }

    private static LabSettings Rule(int n, string mode = LabSettings.RuleModeEither)
    {
        var s = LabSettings.CreateDefault();
        s.IdentificationCellCount = n;
        s.IdentificationRuleMode = mode;
        return s;
    }

    // ── Phase plausibility ────────────────────────────────────────────────

    private static readonly string[] PhaseTyped = { "N", "M", "Jka", "Jkb" };

    /// <summary>
    /// Cells 1-4 react; they are N+ (a perfect anti-N pattern) and Jka+, with cell 5 Jk(a+b-) nonreactive
    /// (a homozygous conflict for anti-Jka). <paramref name="cold"/> puts the reactions at IS (0 at AHG),
    /// otherwise at AHG only (IS 0).
    /// </summary>
    private static AnalysisContext NOrJka(bool cold, int n = 3)
    {
        var cells = new List<PanelCell>
        {
            Cell(PhaseTyped, "1", "N", "M", "Jka"), Cell(PhaseTyped, "2", "N", "Jka"),
            Cell(PhaseTyped, "3", "N", "M", "Jka"), Cell(PhaseTyped, "4", "N", "Jka"),
            Cell(PhaseTyped, "5", "M", "Jka"), Cell(PhaseTyped, "6", "M", "Jkb"),
            Cell(PhaseTyped, "7", "M", "Jkb"), Cell(PhaseTyped, "8", "M", "Jkb"),
        };
        string R(bool reacts) => reacts ? "2+" : "0";
        var reactions = cells.Select((c, i) => cold ? Rx(c.CellNumber, R(i < 4), "0") : Rx(c.CellNumber, "0", R(i < 4))).ToList();
        return Context(PhaseTyped, cells, reactions, Rule(n));
    }

    [Fact]
    public void ColdAntibody_ExplainingAhgOnlyReactions_LosesToAWarmAntibody()
    {
        var s = Solve(NOrJka(cold: false)).AntibodySolution!;
        Assert.Equal(new[] { "anti-Jka" }, s.Antibodies);
        Assert.DoesNotContain("anti-N", s.Antibodies);
        // The anti-N alternative, if listed, carries its phase cost; the chosen set has no phase-implausible cell.
        Assert.Empty(s.PhaseImplausibleCells);
    }

    [Fact]
    public void ColdAntibody_AtImmediateSpin_IsPlausible()
    {
        var s = Solve(NOrJka(cold: true)).AntibodySolution!;
        Assert.Equal(new[] { "anti-N" }, s.Antibodies);
        Assert.Empty(s.PhaseImplausibleCells);
    }

    [Fact]
    public void ImplausiblePhase_IsNamedWhenNothingElseExplains()
    {
        // Only N fits: the cells react at AHG with IS negative, so the set is kept but the phase is reported.
        var cells = new List<PanelCell>
        {
            Cell(PhaseTyped, "1", "N"), Cell(PhaseTyped, "2", "N"), Cell(PhaseTyped, "3", "N", "M"),
            Cell(PhaseTyped, "4", "M"), Cell(PhaseTyped, "5", "M"), Cell(PhaseTyped, "6", "M"),
        };
        var reactions = cells.Select((c, i) => Rx(c.CellNumber, "0", i < 3 ? "2+" : "0")).ToList();
        var s = Solve(Context(PhaseTyped, cells, reactions, Rule(3))).AntibodySolution!;
        Assert.Contains("anti-N", s.Antibodies);
        Assert.Equal(3, s.PhaseImplausibleCells.Count);
        Assert.Contains("cold-reacting", s.PhaseImplausibleCells[0], StringComparison.Ordinal);
        Assert.Contains("Phase:", s.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void IgGAntibody_ExplainingImmediateSpinOnlyReactions_IsImplausible()
    {
        // Cells 1-3 react at IS only, AHG 0. They are Jka+ (a perfect pattern) and N+ with one heterozygous
        // N+ cell nonreactive: the cold anti-N is preferred over the IgG anti-Jka.
        var cells = new List<PanelCell>
        {
            Cell(PhaseTyped, "1", "N", "Jka"), Cell(PhaseTyped, "2", "N", "Jka"), Cell(PhaseTyped, "3", "N", "Jka"),
            Cell(PhaseTyped, "4", "N", "M", "Jkb"), Cell(PhaseTyped, "5", "M", "Jkb"), Cell(PhaseTyped, "6", "M", "Jkb"),
        };
        var reactions = cells.Select((c, i) => Rx(c.CellNumber, i < 3 ? "2+" : "0", "0")).ToList();
        var s = Solve(Context(PhaseTyped, cells, reactions, Rule(3))).AntibodySolution!;
        Assert.Equal(new[] { "anti-N" }, s.Antibodies);
    }

    [Fact]
    public void ExpectedPhases_FollowTheColdList_AndKeepAntiMOpen()
    {
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Cold, MultipleAntibodySolverStage.ExpectedPhaseOf("N"));
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Cold, MultipleAntibodySolverStage.ExpectedPhaseOf("Lea"));
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Cold, MultipleAntibodySolverStage.ExpectedPhaseOf("P1"));
        // Anti-M is often IgG: either phase.
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Any, MultipleAntibodySolverStage.ExpectedPhaseOf("M"));
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Warm, MultipleAntibodySolverStage.ExpectedPhaseOf("K"));
        // Case-sensitive: c and C, k and K are both warm, and not confused with anything cold.
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Warm, MultipleAntibodySolverStage.ExpectedPhaseOf("c"));
        Assert.Equal(MultipleAntibodySolverStage.ExpectedPhase.Any, MultipleAntibodySolverStage.ExpectedPhaseOf("n"));
    }

    // ── Variable-expression conflicts are counted and shown ───────────────

    private static readonly string[] LewisTyped = { "Lea", "Leb", "K", "k" };

    [Fact]
    public void VariableExpressionConflicts_AreListed_NeverHiddenAsNoConflict()
    {
        // Leb+ cells 1-2 react at IS; Leb+ cells 3-7 do not; Leb- cells 8-9 do not. Only anti-Leb covers the
        // reactive cells, so it is the set, and its five nonreactive Leb+ cells are its conflicts.
        var cells = new List<PanelCell>
        {
            Cell(LewisTyped, "1", "Leb", "k"), Cell(LewisTyped, "2", "Leb", "k"),
            Cell(LewisTyped, "3", "Leb", "k"), Cell(LewisTyped, "4", "Leb", "k"), Cell(LewisTyped, "5", "Leb", "k"),
            Cell(LewisTyped, "6", "Leb", "k"), Cell(LewisTyped, "7", "Leb", "k"),
            Cell(LewisTyped, "8", "Lea", "k"), Cell(LewisTyped, "9", "Lea", "k"),
        };
        var reactions = cells.Select((c, i) => Rx(c.CellNumber, i < 2 ? "2+" : "0", "0")).ToList();
        var context = Context(LewisTyped, cells, reactions, Rule(3));
        context.Settings.SolverConsidersRuledOut = true;
        var s = Solve(context).AntibodySolution!;
        Assert.Contains("anti-Leb", s.Antibodies);
        Assert.Equal(5, s.ConflictingCells.Count(c => c.Contains("Leb+ (variable expression)", StringComparison.Ordinal)));
        Assert.DoesNotContain("no conflicting nonreactive cell", s.Explanation, StringComparison.Ordinal);
        Assert.Contains("5 conflicting nonreactive cell(s)", s.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void LewisOnFicin_IsUnknown_SoAnotherAntibodyIsNotNeededForItsEnzymeReactions()
    {
        // Anti-Lea at IS on untreated and ficin-treated cells. The treatment table takes Lewis as destroyed by
        // ficin (for rule-out gating), but the ficin cells still react: reading Lea as absent there would make
        // anti-K (on ficin cell 3, with a heterozygous K+ cell 4 nonreactive) "explain" them.
        var cells = new List<PanelCell>
        {
            Cell(LewisTyped, "1", "Lea", "k"), Cell(LewisTyped, "2", "Lea", "k"), Cell(LewisTyped, "3", "Lea", "K", "k"),
            Cell(LewisTyped, "4", "Leb", "K", "k"), Cell(LewisTyped, "5", "Leb", "k"), Cell(LewisTyped, "6", "Leb", "k"),
        };
        var reactions = new List<Reaction>();
        foreach (var (runId, grade) in new[] { (10, "2+"), (11, "3+") })
            foreach (var c in cells)
                reactions.Add(new Reaction
                {
                    RunId = runId, PanelId = PanelId, CellNumber = c.CellNumber,
                    IS = c.Antigens["Lea"] == "+" ? grade : "0", C37 = "0", AHG = "0", CC = "2+",
                });
        var untreated = new PanelRun { RunId = 10, PanelId = PanelId, SpecimenId = "HAND-BUILT" };
        var ficin = new PanelRun { RunId = 11, PanelId = PanelId, SpecimenId = "HAND-BUILT", CellTreatment = CellTreatment.Ficin };
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: Rule(3))
        {
            Reactions = reactions,
            Runs = new List<PanelRun> { untreated, ficin },
            Contexts = new Dictionary<int, RunContext>
            {
                [10] = new RunContext(untreated, typedAntigens: LewisTyped),
                [11] = new RunContext(ficin, typedAntigens: LewisTyped),
            },
            Antigens = LewisTyped,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        var s = Solve(context).AntibodySolution!;
        Assert.Equal(new[] { "anti-Lea" }, s.Antibodies);
        Assert.Empty(s.UnexplainedCells);
    }

    // ── Compound Rh antigens: anti-e rather than anti-f beside anti-C ─────

    private static readonly string[] RhTyped = { "D", "C", "c", "E", "e", "f", "K", "k" };

    private static PanelCell RhCell(string number, string h1, string h2)
    {
        var hap = new Dictionary<string, string[]>
        {
            ["R1"] = new[] { "D", "C", "e" }, ["R2"] = new[] { "D", "c", "E" }, ["r"] = new[] { "c", "e" },
        };
        var cell = Cell(RhTyped, number, hap[h1].Concat(hap[h2]).Append("k").Distinct().ToArray());
        cell.Antigens["f"] = h1 == "r" || h2 == "r" ? "+" : "-";
        return cell;
    }

    /// <summary>
    /// An R2R2 patient with anti-C (2+) and anti-e (3+): every e+ cell is either r (f+) or R1 (C+), so
    /// anti-f + anti-C explains the panel exactly as well as anti-e + anti-C. R2R2 cells are nonreactive.
    /// </summary>
    private static AnalysisContext CPlusE(int n)
    {
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "r"), RhCell("4", "R1", "r"),
            RhCell("5", "r", "r"), RhCell("6", "r", "r"), RhCell("7", "R2", "r"), RhCell("8", "R2", "r"),
            RhCell("9", "R2", "R2"), RhCell("10", "R2", "R2"), RhCell("11", "R2", "R2"), RhCell("12", "R1", "R2"),
        };
        var grades = new[] { "3+", "3+", "3+", "3+", "3+", "3+", "2+", "2+", "0", "0", "0", "2+" };
        return Context(RhTyped, cells, cells.Select((c, i) => Rx(c.CellNumber, "0", grades[i])).ToList(), Rule(n));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void CompoundF_GivesWayToItsComponent_AndRanksBelowTheSet(int n)
    {
        var context = Solve(CPlusE(n));
        var s = context.AntibodySolution!;
        Assert.Contains("anti-e", s.Antibodies);
        Assert.DoesNotContain("anti-f", s.Antibodies);
        if (context.Suspected.TryGetValue("anti-f", out var f))
        {
            Assert.True(f < s.Antibodies.Where(context.Suspected.ContainsKey).Min(a => context.Suspected[a]));
            Assert.False(context.SuspectedStatistics["anti-f"].MeetsIdentificationRule);
        }
    }

    [Fact]
    public void ATrueAntiF_KeepsTheCompound()
    {
        // Anti-f alone: only f+ (r-carrying) cells react; c+ f- (R2R2) and e+ f- (R1R1) cells are nonreactive,
        // so neither component explains the pattern without conflicts.
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R2", "R2"), RhCell("4", "R2", "R2"),
            RhCell("5", "r", "r"), RhCell("6", "r", "r"), RhCell("7", "R1", "r"), RhCell("8", "R2", "r"), RhCell("9", "R1", "R2"),
        };
        var grades = new[] { "0", "0", "0", "0", "2+", "2+", "2+", "2+", "0" };
        var s = Solve(Context(RhTyped, cells, cells.Select((c, i) => Rx(c.CellNumber, "0", grades[i])).ToList(), Rule(3))).AntibodySolution!;
        Assert.Equal(new[] { "anti-f" }, s.Antibodies);
        Assert.Empty(s.CompoundNote);
    }

    // ── Passengers outside the set ────────────────────────────────────────

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void AntiF_BesideAntiC_IsNotSeparatelyDemonstrated_WithNoOwnCellTested(int n)
    {
        // Anti-c alone: every f+ cell is c+, so anti-f's cell counts meet the rule on anti-c's reactions.
        var cells = new List<PanelCell>
        {
            RhCell("1", "R1", "R1"), RhCell("2", "R1", "R1"), RhCell("3", "R1", "R1"),
            RhCell("4", "r", "r"), RhCell("5", "r", "r"), RhCell("6", "R1", "r"), RhCell("7", "R2", "r"), RhCell("8", "R2", "R2"),
        };
        var grades = new[] { "0", "0", "0", "2+", "2+", "2+", "2+", "2+" };
        var context = Solve(Context(RhTyped, cells, cells.Select((c, i) => Rx(c.CellNumber, "0", grades[i])).ToList(), Rule(n)));
        Assert.Equal(new[] { "anti-c" }, context.AntibodySolution!.Antibodies);
        Assert.True(context.SuspectedStatistics["anti-c"].MeetsIdentificationRule);
        if (context.SuspectedStatistics.TryGetValue("anti-f", out var f))
        {
            Assert.False(f.MeetsIdentificationRule);
            Assert.Equal(new[] { "anti-c" }, f.NotSeparatelyDemonstratedBy);
            Assert.Equal(0, f.NotSeparatelyDemonstratedCells);
            Assert.Contains("has been tested", f.NotMetReason, StringComparison.Ordinal);
            Assert.Contains($"{n} + {n}", f.CellsStillNeeded, StringComparison.Ordinal);
        }
        Assert.False(context.RuledOut.ContainsKey("anti-f") && context.Suspected.ContainsKey("anti-f"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void RuledOutSetMember_ExplainsAPassengerOutsideTheSet(int n)
    {
        // The solver's best set is a ruled-out anti-E; anti-K's reactive cells are all E+ and its own K+ E- cell is
        // nonreactive. The passenger is not separately demonstrated; the ruled-out member is not given the rule.
        string[] typed = { "K", "k", "E", "e" };
        var cells = new List<PanelCell>
        {
            Cell(typed, "1", "E", "K", "k"), Cell(typed, "2", "E", "e", "K", "k"), Cell(typed, "3", "E", "e", "K", "k"),
            Cell(typed, "4", "E", "e", "k"), Cell(typed, "5", "e", "K", "k"),
            Cell(typed, "6", "e", "k"), Cell(typed, "7", "e", "k"), Cell(typed, "8", "e", "k"),
        };
        var reactions = cells.Select((c, i) => Rx(c.CellNumber, "0", i < 4 ? "2+" : "0")).ToList();
        var context = Context(typed, cells, reactions, Rule(n));
        context.SuspectedStatistics["anti-K"] = new SuspectedStatistics { PositiveAgPositiveCount = 3, NegativeAgNegativeCount = 3, IdentificationRequired = n };
        context.AntibodySolution = new AntibodySetSolution { Antibodies = { "anti-E" }, RuledOutMembers = { "anti-E" }, Applied = true };
        new IdentificationRuleStage().Execute(context);
        var k = context.SuspectedStatistics["anti-K"];
        Assert.False(k.MeetsIdentificationRule);
        Assert.Equal(new[] { "anti-E" }, k.NotSeparatelyDemonstratedBy);
        Assert.Equal(1, k.NotSeparatelyDemonstratedCells);
    }
}
