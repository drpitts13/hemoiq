using System.Text.Json;
using System.Text.RegularExpressions;
using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The analyzer as a pipeline of stages: single stages on small hand-built contexts (no
/// database), the documented stage order, and the stage trace on a real analysis.
/// </summary>
public class AnalysisPipelineTests
{
    private const int PanelId = 1;
    private static readonly string[] Typed = { "K", "k", "E", "e", "M", "N", "Fya", "Fyb" };

    // ── Hand-built context helpers ────────────────────────────────────────

    private static PanelCell Cell(string number, params (string Antigen, string Value)[] antigens)
    {
        var cell = new PanelCell { PanelId = PanelId, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var (antigen, value) in antigens) cell.Antigens[antigen] = value;
        return cell;
    }

    private static Reaction Rx(int runId, string cell, string ahg) => new()
    {
        RunId = runId, PanelId = PanelId, CellNumber = cell,
        IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static PanelRun Run(int runId, CellTreatment cell = CellTreatment.None, SerumTreatment serum = SerumTreatment.None) =>
        new() { RunId = runId, PanelId = PanelId, SpecimenId = "HAND-BUILT", CellTreatment = cell, SerumTreatment = serum };

    /// <summary>A context with one panel, the given runs and reactions, and default settings.</summary>
    private static AnalysisContext Context(List<PanelCell> cells, List<PanelRun> runs, List<Reaction> reactions)
    {
        var context = new AnalysisContext("HAND-BUILT", db: null, updateDb: false, settings: LabSettings.CreateDefault())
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

    /// <summary>
    /// Anti-E picture: three E+ cells react, three E- cells do not. Cell 1 is K+k-, cell 4 is
    /// K+k+ (heterozygous). Every cell except the E+e- cell 1 is e+.
    /// </summary>
    private static AnalysisContext AntiEContext(bool extraReactiveENegativeCell = false)
    {
        var cells = new List<PanelCell>
        {
            Cell("1", ("E", "+"), ("K", "+")),
            Cell("2", ("E", "+"), ("e", "+"), ("k", "+")),
            Cell("3", ("E", "+"), ("e", "+"), ("k", "+")),
            Cell("4", ("e", "+"), ("K", "+"), ("k", "+")),
            Cell("5", ("e", "+"), ("k", "+")),
            Cell("6", ("e", "+"), ("k", "+")),
        };
        var reactions = new List<Reaction>
        {
            Rx(10, "1", "2+"), Rx(10, "2", "2+"), Rx(10, "3", "2+"),
            Rx(10, "4", "0"), Rx(10, "5", "0"), Rx(10, "6", "0"),
        };
        if (extraReactiveENegativeCell)
        {
            cells.Add(Cell("7", ("e", "+"), ("k", "+")));
            reactions.Add(Rx(10, "7", "1+"));
        }
        return Context(cells, new List<PanelRun> { Run(10) }, reactions);
    }

    // ── Rule-out stage ────────────────────────────────────────────────────

    [Fact]
    public void RuleoutStage_CountsHomozygousCells_AndKeepsHeterozygousAsDosageExcluded()
    {
        var context = AntiEContext();
        new RuleoutStage().Execute(context);

        // e: cells 4, 5 and 6 are e+ with E typed negative (homozygous) and nonreactive.
        Assert.Equal(3, context.ObservedRuleouts["anti-e"]);
        Assert.True(context.RuledOut.ContainsKey("anti-e"));
        // K: the only nonreactive K+ cell (4) is K+k+; heterozygous cells are not allowed by default.
        Assert.False(context.ObservedRuleouts.ContainsKey("anti-K"));
        Assert.False(context.RuledOut.ContainsKey("anti-K"));
        var antiK = Assert.Single(context.RuleoutEvaluations, e => e.Antibody == "anti-K");
        Assert.False(antiK.MeetsCriteria);
        Assert.Equal("4", Assert.Single(antiK.DosageExcludedCells).CellNumber);
        // Case-sensitive: anti-k (cells 5 and 6, K-) is a different antibody from anti-K.
        Assert.Equal(2, context.ObservedRuleouts["anti-k"]);
        Assert.True(context.RuledOut.ContainsKey("anti-k"));
        // E: never on a nonreactive cell, so never evaluated or ruled out.
        Assert.DoesNotContain(context.RuleoutEvaluations, e => e.Antibody == "anti-E");
    }

    [Fact]
    public void RuleoutStage_ListsReactiveCellsThatConflictWithARuleout()
    {
        var context = AntiEContext();
        new RuleoutStage().Execute(context);

        var antiE = context.RuleoutEvaluations.Single(e => e.Antibody == "anti-e");
        // Cells 2 and 3 are e+ and reactive (explained by anti-E).
        Assert.Equal(new[] { "2", "3" }, antiE.ConflictingReactiveCells.Select(c => c.CellNumber));
    }

    [Fact]
    public void RuleoutStage_GatesPrewarmAndDestroyedAntigens()
    {
        var cells = new List<PanelCell>
        {
            Cell("1", ("M", "+"), ("Fya", "+")),
            Cell("2", ("M", "+"), ("N", "+"), ("Fya", "+"), ("Fyb", "+")),
        };
        var runs = new List<PanelRun> { Run(20, serum: SerumTreatment.Prewarmed), Run(21, cell: CellTreatment.Ficin) };
        var reactions = new List<Reaction> { Rx(20, "1", "0"), Rx(21, "1", "0"), Rx(21, "2", "0") };
        var context = Context(cells, runs, reactions);

        new RuleoutStage().Execute(context);

        // Prewarm removes cold anti-M, and ficin destroys M: no nonreactive cell rules anti-M out.
        Assert.False(context.RuledOut.ContainsKey("anti-M"));
        Assert.Contains(context.GatedRuleouts, g => g.Antibody == "anti-M" && g.Reason.Contains("prewarmed", StringComparison.Ordinal));
        Assert.Contains(context.GatedRuleouts, g => g.Antibody == "anti-Fya" && g.Reason.Contains("destroyed", StringComparison.Ordinal));
        // Prewarm does not gate a warm antibody: Fya+Fyb- cell 1 on the prewarmed run counts once;
        // the ficin-treated cells do not count.
        Assert.Equal(1, context.ObservedRuleouts["anti-Fya"]);
    }

    // ── Scoring stage ─────────────────────────────────────────────────────

    [Fact]
    public void CandidateScoringStage_ScoresTheAntigenThatFollowsTheReactions()
    {
        var context = AntiEContext();
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);

        // 2×2 table 3/0/0/3: one-sided Fisher p = 1/20; combined (0.95 + 1.0) / 2.
        Assert.Equal(0.05, AnalysisRules.FisherExactOneSided(3, 0, 0, 3), 10);
        Assert.Equal(0.975, context.Suspected["anti-E"]);
        var stats = context.SuspectedStatistics["anti-E"];
        Assert.Equal(3, stats.PositiveAgPositiveCount);
        Assert.Equal(3, stats.NegativeAgNegativeCount);
        Assert.True(stats.MeetsIdentificationRule);
        Assert.Equal(new[] { "anti-E" }, context.Suspected.Keys);
        Assert.True(context.AllScores.ContainsKey("anti-k"));
        Assert.True(context.AllScores["anti-k"] <= context.Settings.ProbabilityThreshold);
    }

    [Fact]
    public void CandidateScoringStage_LeavesOutRunsTheContextExcludes()
    {
        var context = AntiEContext();
        context.PanreactiveUntreatedRunIds.Add(10);
        new CandidateScoringStage().Execute(context);

        Assert.Empty(context.Suspected);
        Assert.Empty(context.AllScores);
    }

    // ── Pattern stage ─────────────────────────────────────────────────────

    [Fact]
    public void PatternMatchingStage_CountsMatchesAndMismatches_AndSkipsRuledOut()
    {
        var context = AntiEContext(extraReactiveENegativeCell: true);
        new RuleoutStage().Execute(context);
        new PatternMatchingStage().Execute(context);

        var best = context.PatternMatches[0];
        Assert.Equal("anti-E", best.Antibody);
        Assert.Equal(3, best.Matches);
        Assert.Equal(1, best.Mismatches);
        Assert.Equal(0.75, best.Confidence);
        // anti-k also has 3 matches and 1 mismatch, but it is ruled out, so it has no pattern.
        Assert.True(context.RuledOut.ContainsKey("anti-k"));
        Assert.DoesNotContain(context.PatternMatches, p => p.Antibody == "anti-k" || p.Antibody == "anti-e");
        Assert.Equal(context.PatternMatches.OrderByDescending(p => p.Confidence).Select(p => p.Confidence),
            context.PatternMatches.Select(p => p.Confidence));
    }

    // ── Pipeline order and trace ──────────────────────────────────────────

    private static readonly string[] DocumentedStages =
    {
        "InputAssembly", "AdsorptionPairing", "Interference", "RuleOut", "DosageEvidence", "CandidateScoring", "ResidualAntibodies",
        "MultipleAntibodySolver", "IdentificationRule", "RuleoutReconsideration", "PatternMatching", "SuspectedEvidence", "AntibodyCombinations",
        "PhaseProbabilities", "DosageEffects", "TreatmentInferences", "LockCheck", "Coverage",
        "AcsEvaluation", "ResultAssembly", "PatientHistory", "SpecialReactionNotes", "ReactionPatterns",
        "MultipleAntibodySeparation", "SelectedCells", "WorkupPlan", "TreatmentComparisons", "LikelihoodScoring", "Explanations", "ClinicalWorkup", "Persist",
    };

    [Fact]
    public void Pipeline_StageOrderAndNames_AreAsDocumented()
    {
        Assert.Equal(DocumentedStages, AnalysisPipeline.Stages.Select(s => s.Name));

        var doc = Path.Combine(RepoRoot(), "docs", "fda-510k", "architecture.md");
        var rows = File.ReadAllLines(doc)
            .Select(l => Regex.Match(l, @"^\| (\d+) \| `(\w+)` \|"))
            .Where(m => m.Success)
            .Select(m => (Order: int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), Name: m.Groups[2].Value))
            .ToList();
        Assert.Equal(Enumerable.Range(1, DocumentedStages.Length), rows.Select(r => r.Order));
        Assert.Equal(DocumentedStages, rows.Select(r => r.Name));
    }

    /// <summary>
    /// Every stage class's "Stage N." comment states its place in the pipeline (and so in the table in
    /// docs/fda-510k/architecture.md), and no other "Stage N" number in the stage sources names a different one.
    /// </summary>
    [Fact]
    public void StageNumberComments_MatchThePipelineOrder()
    {
        var dir = Path.Combine(RepoRoot(), "HemoIQ", "Services", "Analysis");
        var problems = new List<string>();
        for (int i = 0; i < AnalysisPipeline.Stages.Count; i++)
        {
            var type = AnalysisPipeline.Stages[i].GetType().Name;
            var file = Path.Combine(dir, type + ".cs");
            Assert.True(File.Exists(file), $"{type}.cs not found");
            var text = File.ReadAllText(file);
            var numbers = Regex.Matches(text, @"/// Stage (\d+)[. ]").Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToList();
            if (numbers.Count == 0) problems.Add($"{type}: no 'Stage {i + 1}.' comment");
            else if (numbers.Any(n => n != i + 1)) problems.Add($"{type}: says stage {string.Join("/", numbers)}, runs as stage {i + 1}");
        }
        // A reference to another stage by number, such as "the solver (stage 8)", must name that stage's place too.
        var byNumber = AnalysisPipeline.Stages.Select((s, i) => (s.Name, Number: i + 1)).ToDictionary(x => x.Number, x => x.Name);
        foreach (var file in Directory.GetFiles(dir, "*.cs"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"solver \(stage (\d+)\)"))
                if (byNumber[int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)] != "MultipleAntibodySolver")
                    problems.Add($"{Path.GetFileName(file)}: '{m.Value}'");
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Pipeline_RunsStagesOnAHandBuiltContext_AndTracesEach()
    {
        var context = AntiEContext();
        var stages = new IAnalysisStage[] { new AdsorptionPairingStage(), new RuleoutStage(), new CandidateScoringStage() };
        AnalysisPipeline.Run(context, stages);

        Assert.Equal(new[] { "AdsorptionPairing", "RuleOut", "CandidateScoring" }, context.Trace.Select(t => t.Stage));
        Assert.Equal(new[] { 1, 2, 3 }, context.Trace.Select(t => t.Order));
        var scoring = context.Trace[2];
        Assert.Equal(0, scoring.SuspectedBefore);
        Assert.Equal(1, scoring.SuspectedAfter);
        Assert.Contains("anti-E", scoring.Summary, StringComparison.Ordinal);
        Assert.Equal(context.RuledOut.Count, context.Trace[1].RuledOutAfter);
        Assert.All(context.Trace, t => Assert.True(t.ElapsedMilliseconds >= 0));
    }

    [Fact]
    public void AnalyzeSpecimen_RecordsATraceEntryForEveryStage_OutsideTheSerializedResult()
    {
        using var iso = new IsolatedDatabase();
        DemoDataSeeder.Seed(iso.Db);

        var result = iso.Analyzer.AnalyzeSpecimen(DemoDataSeeder.Scenario1Id, updateDb: true);

        Assert.Equal(DocumentedStages, result.StageTrace.Select(t => t.Stage));
        Assert.Equal(Enumerable.Range(1, DocumentedStages.Length), result.StageTrace.Select(t => t.Order));
        var scoring = result.StageTrace.Single(t => t.Stage == "CandidateScoring");
        Assert.Equal(0, scoring.SuspectedBefore);
        Assert.True(scoring.SuspectedAfter > 0);
        Assert.Equal(result.Suspected.Count, result.StageTrace[^1].SuspectedAfter);
        Assert.Equal(result.RuledOut.Count, result.StageTrace[^1].RuledOutAfter);
        Assert.Contains("stored", result.StageTrace[^1].Summary, StringComparison.Ordinal);
        Assert.DoesNotContain("StageTrace", JsonSerializer.Serialize(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AnalyzeSpecimen_WithoutReactions_StopsAfterInputAssembly()
    {
        using var iso = new IsolatedDatabase();

        var result = iso.Analyzer.AnalyzeSpecimen("NO-SUCH-SPECIMEN", updateDb: false);

        Assert.Empty(result.Suspected);
        Assert.Empty(result.Suggestions);
        Assert.Equal("InputAssembly", Assert.Single(result.StageTrace).Stage);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
