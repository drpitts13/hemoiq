using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Round 3 #23–#27: interference found before rule-outs and scoring (cold autoantibody, HTLA, rouleaux,
/// anti-CD38), the single unexplained reaction flag, passive anti-D, and the phenotype-based adsorption model.
/// Small hand-built panels, no database, except where the database is the subject.
/// </summary>
public class InterferenceTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "D", "C", "c", "E", "e", "K", "k", "Fya", "Fyb", "Jka", "Jkb" };

    // ── Helpers ───────────────────────────────────────────────────────────

    private static PanelCell Cell(string number, params string[] positive)
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var ag in positive) cell.Antigens[ag] = "+";
        return cell;
    }

    private static Reaction Rx(int runId, string cell, string ahg, string isPhase = "0", string c37 = "0") => new()
    {
        RunId = runId, PanelId = PanelId, CellNumber = cell,
        IS = isPhase, C37 = c37, AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static PanelRun Run(int runId, CellTreatment cell = CellTreatment.None, SerumTreatment serum = SerumTreatment.None) =>
        new() { RunId = runId, PanelId = PanelId, SpecimenId = "HAND-BUILT", CellTreatment = cell, SerumTreatment = serum };

    private static AnalysisContext Context(List<PanelCell> cells, List<PanelRun> runs, List<Reaction> reactions, LabSettings? settings = null)
    {
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: settings ?? LabSettings.CreateDefault())
        {
            Reactions = reactions,
            Runs = runs,
            Contexts = runs.ToDictionary(r => r.RunId, r => new RunContext(r, typedAntigens: Typed)),
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(PanelId, "Hand panel", cells);
        return context;
    }

    /// <summary>Eight cells: 1–3 K+ (k+), 4–8 K−; cells 1, 4, 5 E+; every cell e+ and c+.</summary>
    private static List<PanelCell> Cells() => new()
    {
        Cell("1", "K", "k", "E", "e", "c", "Jkb"),
        Cell("2", "K", "k", "e", "c", "Jka"),
        Cell("3", "K", "k", "e", "c", "Jkb"),
        Cell("4", "k", "E", "e", "c", "Jka"),
        Cell("5", "k", "E", "e", "c", "Jkb"),
        Cell("6", "k", "e", "c", "Jka"),
        Cell("7", "k", "e", "c", "Jkb"),
        Cell("8", "k", "e", "c", "Jka"),
    };

    private static void RunScoring(AnalysisContext context)
    {
        context.Interference = InterferenceStage.Detect(context, new DatProfile(), null);
        context.ScoringByRun = context.Interference.Apply(context.ByRun);
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);
    }

    // ── #23 Cold autoantibody ─────────────────────────────────────────────

    /// <summary>Cold autoantibody (every cell and the autocontrol 2+ at IS) with an IgG anti-K (K+ cells 3+ at AHG).</summary>
    private static AnalysisContext ColdPlusAntiK(LabSettings? settings = null)
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, c.Antigens["K"] == "+" ? "3+" : "0", isPhase: "2+")).ToList();
        reactions.Add(Rx(10, "AC", "0", isPhase: "2+"));
        return Context(Cells(), new List<PanelRun> { Run(10) }, reactions, settings);
    }

    [Fact]
    public void Cold_IsOnlyCellsAreSetAside_NeitherConflictNorRuleout()
    {
        var context = ColdPlusAntiK();
        RunScoring(context);

        var cold = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.ColdAutoantibody, cold.Kind);
        Assert.True(cold.Applied);
        Assert.Equal(new[] { "4", "5", "6", "7", "8", "AC" }, cold.SetAsideCells);
        // Set-aside cells read NT in the scoring view; the reactions as entered are unchanged.
        var view = context.ScoringByRun[10].Single(r => r.CellNumber == "4");
        Assert.Equal(ReactionGrade.NotTested, view.IS);
        Assert.Equal("2+", context.ByRun[10].Single(r => r.CellNumber == "4").IS);
        // No rule-out comes from a set-aside cell, and the K− cold reactions are no longer conflicts.
        Assert.Empty(context.RuledOut);
        Assert.True(context.Suspected.ContainsKey("anti-K"));
        Assert.Equal(0, context.SuspectedStatistics["anti-K"].NegativeAgNegativeCount);
        Assert.Equal(1.0, context.SuspectedStatistics["anti-K"].PatternScore);
    }

    [Fact]
    public void Cold_SwitchedOff_IsReportedButEveryReactionIsReadAsEntered()
    {
        var settings = LabSettings.CreateDefault();
        settings.InterferenceSetAsideCold = false;
        var context = ColdPlusAntiK(settings);
        RunScoring(context);

        var cold = Assert.Single(context.Interference.Adjustments);
        Assert.False(cold.Applied);
        Assert.Contains("switched off", cold.Explanation, StringComparison.Ordinal);
        Assert.Same(context.ByRun, context.ScoringByRun);
    }

    [Fact]
    public void Cold_WithoutAReactiveAutocontrol_IsNotAnAutoantibody()
    {
        // A cold alloantibody to a common antigen (anti-M-like) reacts at IS on most cells but not with the
        // patient's own cells: nothing is set aside.
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, "0", isPhase: c.CellNumber == "8" ? "0" : "2+")).ToList();
        reactions.Add(Rx(10, "AC", "0"));
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);

        Assert.Empty(InterferenceStage.Detect(context, new DatProfile(), null).Adjustments);
    }

    // ── #23 HTLA ──────────────────────────────────────────────────────────

    /// <summary>HTLA (every cell w+ or 1+ at AHG) with an anti-Jkb (Jkb+ cells 3+); autocontrol nonreactive.</summary>
    private static AnalysisContext HtlaPlusAntiJkb(bool oneNonreactiveCell = false)
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber,
            c.Antigens["Jkb"] == "+" ? "3+" : int.Parse(c.CellNumber) % 2 == 0 ? "w+" : "1+")).ToList();
        if (oneNonreactiveCell) reactions[^1] = Rx(10, "8", "0");
        reactions.Add(Rx(10, "AC", "0"));
        return Context(Cells(), new List<PanelRun> { Run(10) }, reactions);
    }

    [Fact]
    public void Htla_WeakIatOnlyCellsAreSetAside_SoTheStrongerAntibodyIsScored()
    {
        var context = HtlaPlusAntiJkb();
        RunScoring(context);

        var htla = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.Htla, htla.Kind);
        Assert.Equal(new[] { "2", "4", "6", "8" }, htla.SetAsideCells);
        Assert.True(context.Suspected.ContainsKey("anti-Jkb"));
        Assert.Empty(context.RuledOut);
        // The HTLA pattern note is offered to the stage-20 report.
        Assert.Contains(context.Interference.PatternNotes, n => n.Kind == ReactionPatternClassifier.Htla);
    }

    [Fact]
    public void Htla_NotFound_WhenAnyCellIsNonreactive()
    {
        var context = HtlaPlusAntiJkb(oneNonreactiveCell: true);
        Assert.Empty(InterferenceStage.Detect(context, new DatProfile(), null).Adjustments);
    }

    [Fact]
    public void Htla_NotFound_ForTwoAlloantibodiesWithWeakerHeterozygousCells()
    {
        // Anti-Jka + anti-Jkb: every cell reacts, five strongly and three weakly. The weak cells are a minority and
        // lack no antigen the strong cells share, so this is read as alloantibodies, not HTLA.
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, int.Parse(c.CellNumber) <= 5 ? "3+" : "1+")).ToList();
        reactions.Add(Rx(10, "AC", "0"));
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);

        Assert.Empty(InterferenceStage.Detect(context, new DatProfile(), null).Adjustments);
    }

    [Fact]
    public void Htla_NotFound_WithAPositiveDat()
    {
        var context = HtlaPlusAntiJkb();
        Assert.Empty(InterferenceStage.Detect(context, DatProfile.FromPolyspecific("2+"), null).Adjustments);
    }

    // ── #24 Rouleaux and the single unexplained reaction ──────────────────

    [Fact]
    public void Rouleaux_IsAnd37OnlyOnMostCellsAndTheAutocontrol_SetAsideWithSalineReplacement()
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, "0", isPhase: "2+", c37: "2+")).ToList();
        reactions.Add(Rx(10, "AC", "0", isPhase: "1+", c37: "2+"));
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);
        RunScoring(context);

        var rouleaux = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.Rouleaux, rouleaux.Kind);
        Assert.Equal(9, rouleaux.SetAsideCells.Count);
        Assert.Contains("C37", rouleaux.SetAsidePhases);
        Assert.DoesNotContain("AHG", rouleaux.SetAsidePhases);
        Assert.Contains("saline replacement", rouleaux.Explanation, StringComparison.Ordinal);
        // Only the readings before washing are set aside: the AHG reading is kept, so IgG antibodies are ruled out on it.
        var view = context.ScoringByRun[10].Single(r => r.CellNumber == "1");
        Assert.Equal(ReactionGrade.NotTested, view.IS);
        Assert.Equal(ReactionGrade.NotTested, view.C37);
        Assert.Equal("0", view.AHG);
        Assert.True(context.RuledOut.ContainsKey("anti-c"));
        Assert.Empty(context.Suspected);
        Assert.Contains(context.Interference.PatternNotes, n => n.Kind == InterferenceKind.Rouleaux);
    }

    [Fact]
    public void Rouleaux_NotFound_WithANonreactiveAutocontrol()
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, "0", isPhase: "2+", c37: "2+")).ToList();
        reactions.Add(Rx(10, "AC", "0"));
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);

        Assert.DoesNotContain(InterferenceStage.Detect(context, new DatProfile(), null).Adjustments, a => a.Kind == InterferenceKind.Rouleaux);
    }

    /// <summary>Rouleaux (every cell and the autocontrol 1+ at IS and 37 °C) with an IgG anti-Fya on cells 1, 3, 5 and 7 (2+ at AHG).</summary>
    private static AnalysisContext RouleauxPlusAntiFya(string acAhg = "0", string coldIs = "1+", string c37 = "1+")
    {
        var cells = Cells();
        foreach (var c in cells.Where(c => int.Parse(c.CellNumber) % 2 == 1)) c.Antigens["Fya"] = "+";
        var reactions = cells.Select(c => Rx(10, c.CellNumber, c.Antigens["Fya"] == "+" ? "2+" : "0", isPhase: coldIs, c37: c37)).ToList();
        reactions.Add(Rx(10, "AC", acAhg, isPhase: coldIs, c37: c37));
        return Context(cells, new List<PanelRun> { Run(10) }, reactions);
    }

    [Fact]
    public void Rouleaux_WithAnAlloantibodyOnHalfTheCells_IsFound_AndTheAhgReadingIsKept()
    {
        // Half the cells react at AHG (anti-Fya), so "AHG nonreactive on most cells" cannot hold; rouleaux is read on
        // the IS/37 °C picture across every cell with the autocontrol, and only the readings before washing are set aside.
        var context = RouleauxPlusAntiFya();
        RunScoring(context);

        var rouleaux = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.Rouleaux, rouleaux.Kind);
        Assert.Equal(9, rouleaux.SetAsideCells.Count);
        Assert.Contains("only 4 cell(s) react at AHG", rouleaux.Explanation, StringComparison.Ordinal);
        var fyaPos = context.ScoringByRun[10].Single(r => r.CellNumber == "1");
        Assert.Equal(ReactionGrade.NotTested, fyaPos.IS);
        Assert.Equal("2+", fyaPos.AHG);
        // The four Fya− cells are nonreactive at AHG and now count for anti-Fya (before, they were set aside entirely).
        Assert.True(context.Suspected.ContainsKey("anti-Fya"));
        Assert.Equal(4, context.SuspectedStatistics["anti-Fya"].NegativeAgNegativeCount);
        Assert.Equal(4, context.SuspectedStatistics["anti-Fya"].PositiveAgPositiveCount);
        Assert.Equal(1.0, context.SuspectedStatistics["anti-Fya"].PatternScore);
    }

    [Fact]
    public void Rouleaux_NotFound_ForAColdAutoantibody_WeakerAt37()
    {
        // Strongest at IS and weaker at 37 °C: the cold-autoantibody picture, not rouleaux. The cold rule then applies; it
        // sets aside only cells reacting at IS/RT alone, so these 37 °C-reactive cells are read as entered.
        var context = RouleauxPlusAntiFya(coldIs: "3+", c37: "1+");
        var model = InterferenceStage.Detect(context, new DatProfile(), null);

        Assert.DoesNotContain(model.Adjustments, a => a.Kind == InterferenceKind.Rouleaux);
        Assert.True(model.NothingSetAside);

        // Cold-only reactions (IS 3+, nothing at 37 °C) with a cold autocontrol: the cold rule sets the cells aside.
        var cold = InterferenceStage.Detect(RouleauxPlusAntiFya(coldIs: "3+", c37: "0"), new DatProfile(), null);
        Assert.DoesNotContain(cold.Adjustments, a => a.Kind == InterferenceKind.Rouleaux);
        Assert.Contains(cold.Adjustments, a => a.Kind == InterferenceKind.ColdAutoantibody);
    }

    [Fact]
    public void Rouleaux_NotFound_ForTheWarmAutoantibodyPicture()
    {
        // The autocontrol reacts at AHG, or the DAT is positive: a warm autoantibody, not rouleaux.
        Assert.DoesNotContain(InterferenceStage.Detect(RouleauxPlusAntiFya(acAhg: "2+"), new DatProfile(), null).Adjustments,
            a => a.Kind == InterferenceKind.Rouleaux);
        Assert.DoesNotContain(InterferenceStage.Detect(RouleauxPlusAntiFya(), DatProfile.FromPolyspecific("2+"), null).Adjustments,
            a => a.Kind == InterferenceKind.Rouleaux);
    }

    [Fact]
    public void Rouleaux_NotFound_WhenAlmostEveryCellReactsAtAhg()
    {
        // AHG reactivity on almost every cell is panreactive IgG under the IS/37 °C reactions, not rouleaux.
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, c.CellNumber == "8" ? "0" : "2+", isPhase: "1+", c37: "1+")).ToList();
        reactions.Add(Rx(10, "AC", "0", isPhase: "1+", c37: "1+"));
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);

        Assert.DoesNotContain(InterferenceStage.Detect(context, new DatProfile(), null).Adjustments, a => a.Kind == InterferenceKind.Rouleaux);
    }

    /// <summary>Anti-E (cells 1, 4, 5 react 3+) plus one weak reaction on <paramref name="extra"/>.</summary>
    private static AnalysisContext AntiEPlus(params string[] extra)
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber,
            c.Antigens["E"] == "+" ? "3+" : extra.Contains(c.CellNumber) ? "w+" : "0")).ToList();
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions);
        context.Suspected["anti-E"] = 0.9;
        return context;
    }

    [Fact]
    public void SingleUnexplainedReaction_IsFlaggedAsAPossibleRandomFalsePositive()
    {
        var note = ReactionPatternStage.PossibleFalsePositive(AntiEPlus("7"), new[] { "anti-E" });

        Assert.NotNull(note);
        Assert.Equal(InterferenceKind.PossibleFalsePositive, note!.Kind);
        Assert.Equal(new[] { "7" }, note.SupportingCells);
        Assert.Contains("random false positive", note.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoUnexplainedReactions_AreNotFlagged()
    {
        Assert.Null(ReactionPatternStage.PossibleFalsePositive(AntiEPlus("7", "8"), new[] { "anti-E" }));
        Assert.Null(ReactionPatternStage.PossibleFalsePositive(AntiEPlus(), new[] { "anti-E" }));
    }

    // ── #25 Anti-CD38 ─────────────────────────────────────────────────────

    /// <summary>Untreated run: every cell 2+ at AHG (K+ cells 3+), autocontrol 0. Optional DTT run: anti-Fya only.</summary>
    private static AnalysisContext AntiCd38(bool dttRun, LabSettings? settings = null)
    {
        var cells = Cells();
        cells[0].Antigens["Fya"] = "+";
        cells[3].Antigens["Fya"] = "+";
        cells[5].Antigens["Fya"] = "+";
        var reactions = cells.Select(c => Rx(10, c.CellNumber, c.Antigens["K"] == "+" ? "3+" : "2+")).ToList();
        reactions.Add(Rx(10, "AC", "0"));
        var runs = new List<PanelRun> { Run(10) };
        if (dttRun)
        {
            runs.Add(Run(11, CellTreatment.DTT));
            reactions.AddRange(cells.Select(c => Rx(11, c.CellNumber, c.Antigens["Fya"] == "+" ? "2+" : "0")));
            reactions.Add(Rx(11, "AC", "0"));
        }
        return Context(cells, runs, reactions, settings);
    }

    [Fact]
    public void AntiCd38_ResolvedByDtt_LeavesTheUntreatedRunOut_AndRecommendsAKNegativeStrategy()
    {
        var context = AntiCd38(dttRun: true);
        RunScoring(context);

        var cd38 = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.AntiCd38, cd38.Kind);
        Assert.True(cd38.WholeRun);
        Assert.True(cd38.Applied);
        Assert.False(context.ScoringByRun.ContainsKey(10));
        Assert.True(context.ScoringByRun.ContainsKey(11));
        Assert.Contains("K-negative", cd38.Explanation, StringComparison.Ordinal);
        // K+ cells react 3+ against 2+ on K− cells: strength evidence that anti-K is not excluded.
        Assert.Contains("anti-K is not excluded", cd38.Explanation, StringComparison.Ordinal);
        // Only the DTT run is scored: anti-Fya is found, and the panreactivity suggests nothing else.
        Assert.True(context.Suspected.ContainsKey("anti-Fya"));
        Assert.False(context.Suspected.ContainsKey("anti-k"));
        Assert.False(context.RuledOut.ContainsKey("anti-K"));
    }

    [Fact]
    public void AntiCd38_DttScoringSwitchedOff_ScoresTheUntreatedRunAsEntered()
    {
        var settings = LabSettings.CreateDefault();
        settings.InterferenceDttScoring = false;
        var context = AntiCd38(dttRun: true, settings);
        RunScoring(context);

        Assert.False(Assert.Single(context.Interference.Adjustments).Applied);
        Assert.True(context.ScoringByRun.ContainsKey(10));
    }

    [Fact]
    public void AntiCd38_WithoutDtt_IsReportedOnlyWhenTherapyIsRecorded()
    {
        Assert.Empty(InterferenceStage.Detect(AntiCd38(dttRun: false), new DatProfile(), null).PatternNotes);

        var model = InterferenceStage.Detect(AntiCd38(dttRun: false), DatProfile.FromPolyspecific("0"), "the specimen notes mention daratumumab");
        var note = Assert.Single(model.PatternNotes);
        Assert.Equal(InterferenceKind.AntiCd38, note.Kind);
        Assert.Contains("test DTT-treated panel cells", note.Explanation, StringComparison.Ordinal);
        Assert.True(model.NothingSetAside);
    }

    [Fact]
    public void AntiCd38_NotWithAStronglyPositiveDat()
    {
        Assert.Empty(InterferenceStage.Detect(AntiCd38(dttRun: true), DatProfile.FromPolyspecific("3+"), "daratumumab").Adjustments);
    }

    /// <summary>Anti-CD38 baseline 1+ at AHG on every cell, with an anti-K making the K+ cells (1–3) react 3+; autocontrol 0; no DTT run.</summary>
    private static AnalysisContext AntiCd38PlusAntiK()
    {
        var reactions = Cells().Select(c => Rx(10, c.CellNumber, c.Antigens["K"] == "+" ? "3+" : "1+")).ToList();
        reactions.Add(Rx(10, "AC", "0"));
        return Context(Cells(), new List<PanelRun> { Run(10) }, reactions);
    }

    [Fact]
    public void AntiCd38_WithTherapy_AStrongerSubsetDoesNotBreakTheBaseline_AndTakesPrecedenceOverHtla()
    {
        var context = AntiCd38PlusAntiK();
        context.Interference = InterferenceStage.Detect(context, DatProfile.FromPolyspecific("0"), "the specimen notes mention daratumumab");
        context.ScoringByRun = context.Interference.Apply(context.ByRun);
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);

        // Grades 3+ over 1+ are not uniform, but the baseline (five cells at 1+) is; the K+ cells are a possible alloantibody.
        var cd38 = Assert.Single(context.Interference.Adjustments);
        Assert.Equal(InterferenceKind.AntiCd38, cd38.Kind);
        Assert.False(cd38.WholeRun);
        Assert.True(cd38.Applied);
        Assert.Equal(new[] { "4", "5", "6", "7", "8" }, cd38.SetAsideCells);
        Assert.Contains("possible underlying alloantibody", cd38.Explanation, StringComparison.Ordinal);
        Assert.Contains("anti-K is not excluded", cd38.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(context.Interference.Adjustments, a => a.Kind == InterferenceKind.Htla);
        Assert.True(context.Suspected.ContainsKey("anti-K"));
        Assert.Equal(0, context.SuspectedStatistics["anti-K"].NegativeAgNegativeCount);

        // The stage-20 report keeps AntiCD38 and drops the classifier's HTLA note, saying why.
        var result = new AnalysisResult
        {
            ReactionPatterns = new List<ReactionPatternNote> { new() { Kind = ReactionPatternClassifier.Htla, Explanation = "weak IAT" } },
        };
        ReactionPatternStage.AddInterference(context, result);
        Assert.DoesNotContain(result.ReactionPatterns, p => p.Kind == ReactionPatternClassifier.Htla);
        var note = Assert.Single(result.ReactionPatterns, p => p.Kind == InterferenceKind.AntiCd38);
        Assert.Contains("resembles an HTLA antibody", note.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AntiCd38_BaselineSwitchedOff_IsReportedButReadAsEntered()
    {
        var settings = LabSettings.CreateDefault();
        settings.InterferenceSetAsideAntiCd38Baseline = false;
        var reactions = AntiCd38PlusAntiK().Reactions;
        var context = Context(Cells(), new List<PanelRun> { Run(10) }, reactions, settings);
        var model = InterferenceStage.Detect(context, new DatProfile(), "daratumumab");

        Assert.False(Assert.Single(model.Adjustments).Applied);
        Assert.True(model.NothingSetAside);
    }

    [Fact]
    public void AntiCd38_StrongerSubset_WithoutTherapy_IsNotClaimed()
    {
        // No therapy on record: a non-uniform picture is not anti-CD38 (here the HTLA picture with an underlying anti-K).
        var model = InterferenceStage.Detect(AntiCd38PlusAntiK(), new DatProfile(), null);

        Assert.DoesNotContain(model.Adjustments, a => a.Kind == InterferenceKind.AntiCd38);
        Assert.Contains(model.Adjustments, a => a.Kind == InterferenceKind.Htla);
        Assert.Empty(model.UnrecordedAntiCd38Pictures);
    }

    [Fact]
    public void AntiCd38_UniformPicture_WithoutTherapyOrDtt_AsksAboutTherapy_WithoutClaimingIt()
    {
        var model = InterferenceStage.Detect(AntiCd38(dttRun: false), DatProfile.FromPolyspecific("0"), null);

        Assert.DoesNotContain(model.PatternNotes, n => n.Kind == InterferenceKind.AntiCd38);
        var note = InterferenceStage.UnrecordedAntiCd38Note(model);
        Assert.NotNull(note);
        Assert.Contains("ask whether the patient receives an anti-CD38 antibody", note, StringComparison.Ordinal);
        Assert.Contains("DTT-treated panel cells", note, StringComparison.Ordinal);
        // With a DTT run on file, or with the therapy recorded, the question is not asked.
        Assert.Null(InterferenceStage.UnrecordedAntiCd38Note(InterferenceStage.Detect(AntiCd38(dttRun: true), new DatProfile(), null)));
        Assert.Null(InterferenceStage.UnrecordedAntiCd38Note(InterferenceStage.Detect(AntiCd38(dttRun: false), new DatProfile(), "daratumumab")));
    }

    // ── #26 Passive anti-D ────────────────────────────────────────────────

    private static AnalysisContext AntiD(string grade, bool dNegativeReacts = false)
    {
        var cells = new List<PanelCell>
        {
            Cell("1", "D", "C", "e"), Cell("2", "D", "c", "E"), Cell("3", "D", "C", "e"),
            Cell("4", "C", "e"), Cell("5", "c", "e"), Cell("6", "c", "e"),
        };
        var reactions = cells.Select(c => Rx(10, c.CellNumber,
            c.Antigens["D"] == "+" ? grade : dNegativeReacts && c.CellNumber == "5" ? "2+" : "0")).ToList();
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        context.Suspected["anti-D"] = 0.95;
        if (dNegativeReacts) context.Suspected["anti-C"] = 0.8;
        return context;
    }

    private static Specimen RhigSpecimen(string? rhig) => new()
    {
        AccessionNumber = "HAND-BUILT", CollectedAt = "2026-06-01 08:00", CreatedDate = "2026-06-01", RhigDate = rhig,
    };

    [Fact]
    public void PassiveAntiD_WeakAndDOnly_WithinTheWindow_IsProbablyPassive()
    {
        var finding = PassiveAntiDCheck.Assess(AntiD("w+"), RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84);

        Assert.NotNull(finding);
        Assert.True(finding!.ProbablyPassive);
        Assert.Equal("Probably passive anti-D", finding.Label);
        Assert.Equal(22, finding.DaysSinceRhig);
        Assert.Contains("titer", finding.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void PassiveAntiD_StrongOrNotDOnly_IsOnlyPossiblyPassive_AndOthersAreWorkedUp()
    {
        var strong = PassiveAntiDCheck.Assess(AntiD("3+"), RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84);
        Assert.False(strong!.ProbablyPassive);
        Assert.False(strong.Weak);

        var withC = PassiveAntiDCheck.Assess(AntiD("1+", dNegativeReacts: true), RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84);
        Assert.False(withC!.DOnly);
        Assert.Equal("Possibly passive anti-D", withC.Label);
        Assert.Contains("worked up as usual", withC.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void PassiveAntiD_DNegativeCellsAnotherAntibodyExplains_DoNotBreakDOnly()
    {
        // Weak anti-D with an immune anti-K: the D− K+ cell reacts 3+ because of anti-K, so it says nothing about anti-D.
        var cells = new List<PanelCell>
        {
            Cell("1", "D", "C", "e"), Cell("2", "D", "c", "E"), Cell("3", "D", "C", "e"),
            Cell("4", "c", "e", "K"), Cell("5", "c", "e"), Cell("6", "c", "e"),
        };
        var reactions = cells.Select(c => Rx(10, c.CellNumber,
            c.Antigens["K"] == "+" ? "3+" : c.Antigens["D"] == "+" ? "1+" : "0")).ToList();
        var context = Context(cells, new List<PanelRun> { Run(10) }, reactions);
        context.Suspected["anti-D"] = 0.95;

        // Without anti-K suspected the D− cell counts against "D-only".
        Assert.False(PassiveAntiDCheck.Assess(context, RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84)!.DOnly);

        // Anti-K suspected, or only in the solver's antibody set: the cell is explained, and the anti-D is probably passive.
        context.Suspected["anti-K"] = 0.9;
        var finding = PassiveAntiDCheck.Assess(context, RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84);
        Assert.True(finding!.DOnly);
        Assert.True(finding.ProbablyPassive);
        Assert.Contains("worked up as usual", finding.Explanation, StringComparison.Ordinal);

        context.Suspected.Remove("anti-K");
        context.AntibodySolution = new AntibodySetSolution { Antibodies = new List<string> { "anti-D", "anti-K" } };
        Assert.True(PassiveAntiDCheck.Assess(context, RhigSpecimen("2026-05-10"), Array.Empty<RhigDose>(), 84)!.ProbablyPassive);
    }

    [Fact]
    public void PassiveAntiD_OutsideTheWindowOrWithoutRhig_IsNotAssessed()
    {
        Assert.Null(PassiveAntiDCheck.Assess(AntiD("w+"), RhigSpecimen("2025-01-10"), Array.Empty<RhigDose>(), 84));
        Assert.Null(PassiveAntiDCheck.Assess(AntiD("w+"), RhigSpecimen(null), Array.Empty<RhigDose>(), 84));
        var dose = new RhigDose { Mrn = "M1", DoseDate = "2026-05-20", DoseMicrograms = 300 };
        Assert.Equal(12, PassiveAntiDCheck.Assess(AntiD("w+"), RhigSpecimen(null), new[] { dose }, 84)!.DaysSinceRhig);
    }

    // ── #27 Phenotype-based adsorption ────────────────────────────────────

    [Fact]
    public void Adsorption_FixedListsStayForExistingRuns()
    {
        Assert.Equal(new[] { "anti-D", "anti-C", "anti-e" },
            AdsorptionModel.RemovedAntibodies(Run(1, serum: SerumTreatment.AlloAdsorptionR1R1)));
        Assert.Empty(AdsorptionModel.RemovedAntibodies(Run(1, serum: SerumTreatment.AutoAdsorption)));
        Assert.Empty(AdsorptionModel.RemovedAntibodies(Run(1, serum: SerumTreatment.AlloAdsorption)));
    }

    [Fact]
    public void Adsorption_RecordedPhenotype_DecidesRemovedAndExpectedToRemain()
    {
        var run = Run(1, serum: SerumTreatment.AlloAdsorption);
        run.AdsorbingPhenotype = "R2R2 K- Fy(a+b-) Jk(a-b+)";

        var removed = AdsorptionModel.RemovedAntibodies(run);
        Assert.Equal(new[] { "anti-D", "anti-E", "anti-Fya", "anti-Jkb", "anti-c" }, removed.OrderBy(a => a, StringComparer.Ordinal));
        Assert.Equal(new[] { "anti-C", "anti-e", "anti-K", "anti-Fyb", "anti-Jka" },
            AdsorptionModel.ExpectedToRemain(run, Typed));
        // The run context, and so every rule-out and score gate, uses the phenotype.
        Assert.Contains("anti-Fya", new RunContext(run).AbsorbedAntibodies);
    }

    [Fact]
    public void Adsorption_FixedRunWithAPhenotype_AddsTheAntigensRecorded()
    {
        var run = Run(1, serum: SerumTreatment.AlloAdsorptionR1R1);
        run.AdsorbingPhenotype = "K+ Jk(a-)";

        var removed = AdsorptionModel.RemovedAntibodies(run);
        Assert.Contains("anti-K", removed);
        Assert.Contains("anti-C", removed);
        Assert.Contains("anti-Jka", AdsorptionModel.ExpectedToRemain(run, Typed));
        Assert.Contains("anti-E", AdsorptionModel.ExpectedToRemain(run, Typed));
    }

    [Fact]
    public void AdsorptionPairing_AssessesRemovedRemainAndCompleteness()
    {
        var run = Run(11, serum: SerumTreatment.AlloAdsorption);
        run.AdsorbingPhenotype = "R1R1 K-";
        run.AdsorptionCompleteness = AdsorptionCompleteness.Incomplete;
        var reactions = Cells().Select(c => Rx(11, c.CellNumber, "1+")).ToList();
        var context = Context(Cells(), new List<PanelRun> { Run(10), run }, reactions);

        var assessment = Assert.Single(AdsorptionPairingStage.Assess(context));
        Assert.Equal("run", assessment.Source);
        Assert.Contains("anti-C", assessment.Removed);
        Assert.Contains("anti-K", assessment.ExpectedToRemain);
        Assert.Contains("recorded as incomplete", assessment.Explanation, StringComparison.Ordinal);
        Assert.Contains("still reacts with 8 of 8", assessment.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void AdsorptionPhenotype_IsStoredOnTheRun_AndChangesAreAudited()
    {
        using var iso = new IsolatedDatabase();
        AdsorptionPhenotypeRoundTrip(iso.Db);
    }

    /// <summary>Migration 17 on either backend: the columns, their checks, the audit entry and the validation.</summary>
    internal static void AdsorptionPhenotypeRoundTrip(HemoIQ.Data.DatabaseService db)
    {
        var panelId = db.AddPanel("Adsorb panel", "LOT-1", "Vendor", 3, "2027-12-31", includeAc: true);
        db.AddSpecimen("ADS-1", "plasma");
        db.LinkSpecimenPanel("ADS-1", panelId);
        var runId = db.AddPanelRun("ADS-1", panelId, CellTreatment.None, SerumTreatment.AlloAdsorption, "",
            "R1R1 K- Jk(a-)", AdsorptionCompleteness.Complete);

        var run = db.GetPanelRun(runId)!;
        Assert.Equal("R1R1 K- Jk(a-)", run.AdsorbingPhenotype);
        Assert.Equal(AdsorptionCompleteness.Complete, run.AdsorptionCompleteness);

        db.UpdatePanelRunAdsorption(runId, "R1R1 K- Jk(a-) Fy(a-)", AdsorptionCompleteness.Incomplete);
        run = db.GetPanelRun(runId)!;
        Assert.Equal("R1R1 K- Jk(a-) Fy(a-)", run.AdsorbingPhenotype);
        Assert.Equal(AdsorptionCompleteness.Incomplete, run.AdsorptionCompleteness);
        Assert.Contains(db.GetAuditEvents(), e => e.Action == "update_run_adsorption" && e.EntityId == "ADS-1");

        // Only an adsorbed aliquot carries a phenotype, and the completeness is a known code.
        var untreated = db.GetOrCreateDefaultRun("ADS-1", panelId);
        Assert.Throws<InvalidOperationException>(() => db.UpdatePanelRunAdsorption(untreated, "R1R1", null));
        Assert.Throws<InvalidOperationException>(() => db.UpdatePanelRunAdsorption(runId, "R1R1", "partly"));
    }
}
