using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.Tests.Infrastructure;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Item 20: the supporting likelihood ratio and posterior beside the Fisher score, and the explicit
/// identification-rule status. Values are checked against arithmetic done by hand; the stage must not
/// change any verdict.
/// </summary>
public class LikelihoodScoringTests
{
    private static readonly LikelihoodErrorModel Model = new() { FalsePositive = 0.02, FalseNegative = 0.05, HeterozygousFalseNegative = 0.20 };

    [Fact]
    public void ThreePlusThree_FullExpression_MatchesHandComputedRatio()
    {
        // q = (3 + 1) / (6 + 2) = 0.5. LR = 0.95^3 × 0.98^3 / 0.5^6 = 51.645.
        var counts = new LikelihoodCounts { AgPositiveReactive = 3, AgNegativeNonreactive = 3 };
        var lr = LikelihoodScoringStage.Compute("anti-K", "K", counts, Model, prior: 0.20, priorFromTable: true);

        Assert.Equal(0.5, lr.NullReactiveRate, 10);
        Assert.Equal(51.64509, lr.LikelihoodRatio, 4);
        // Posterior = 0.2 × 51.645 / (0.2 × 51.645 + 0.8) = 0.92811.
        Assert.Equal(0.2 * 51.645087424 / (0.2 * 51.645087424 + 0.8), lr.Posterior, 6);
        Assert.Equal("51.6", lr.LikelihoodRatioDisplay);
        Assert.Contains("not a diagnosis", lr.Summary);
        Assert.Contains("population prior of 0.2", lr.Summary);
    }

    [Fact]
    public void ReactiveAntigenNegativeCell_LowersTheRatioBelowOne()
    {
        // 3 Ag+ reactive, 1 Ag- reactive, 2 Ag- nonreactive: q = 5/8.
        // LR = (0.95/0.625)^3 × (0.02/0.625) × (0.98/0.375)^2 = 0.76749.
        var counts = new LikelihoodCounts { AgPositiveReactive = 3, AgNegativeReactive = 1, AgNegativeNonreactive = 2 };
        var lr = LikelihoodScoringStage.Compute("anti-E", "E", counts, Model, 0.25, true);
        Assert.Equal(0.7674858, lr.LikelihoodRatio, 6);
        Assert.True(lr.Posterior < 0.25);
    }

    [Fact]
    public void HeterozygousCells_UseTheDosageFalseNegativeRate()
    {
        var context = AntiEContext();
        RunScoring(context);
        var result = new AnalysisResult { Suspected = context.Suspected, SuspectedStatistics = context.SuspectedStatistics };
        context.Result = result;

        new LikelihoodScoringStage().Execute(context);

        var lr = result.Likelihoods["anti-E"];
        // Cell 1 is E+e- (homozygous), cells 2 and 3 E+e+ (heterozygous), cells 4-6 E- nonreactive.
        Assert.Equal(1, lr.Counts.AgPositiveReactive);
        Assert.Equal(2, lr.Counts.HeterozygousReactive);
        Assert.Equal(3, lr.Counts.AgNegativeNonreactive);
        // LR = (0.95/0.5) × (0.8/0.5)^2 × (0.98/0.5)^3 = 36.6237; prior 0.25 → posterior 0.92429.
        Assert.Equal(36.623663, lr.LikelihoodRatio, 5);
        Assert.Equal(0.25, lr.Prior);
        Assert.True(lr.PriorFromTable);
        Assert.Equal(0.9242877, lr.Posterior, 6);
    }

    [Fact]
    public void Stage_ChangesNoVerdict()
    {
        var context = AntiEContext();
        RunScoring(context);
        var suspectedBefore = context.Suspected.ToDictionary(kv => kv.Key, kv => kv.Value);
        var metBefore = context.SuspectedStatistics.ToDictionary(kv => kv.Key, kv => kv.Value.MeetsIdentificationRule);
        var ruledOutBefore = context.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        context.Result = new AnalysisResult { Suspected = context.Suspected, SuspectedStatistics = context.SuspectedStatistics, RuledOut = context.RuledOut };

        new LikelihoodScoringStage().Execute(context);

        Assert.Equal(suspectedBefore, context.Suspected);
        Assert.Equal(metBefore, context.SuspectedStatistics.ToDictionary(kv => kv.Key, kv => kv.Value.MeetsIdentificationRule));
        Assert.Equal(ruledOutBefore, context.RuledOut.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList());
    }

    [Theory]
    [InlineData(3, 3, 3, true, "Meets 3 + 3")]
    [InlineData(2, 2, 3, true, "Meets lab rule 2 + 2 with 2 + 3 cells; 3 + 3 not met (needs 1 more antigen-positive reactive cell)")]
    [InlineData(2, 3, 2, true, "Meets lab rule 2 + 2 with 3 + 2 cells; 3 + 3 not met (needs 1 more antigen-negative nonreactive cell)")]
    [InlineData(2, 2, 2, true, "Meets lab rule 2 + 2 with 2 + 2 cells; 3 + 3 not met (needs 1 more antigen-positive reactive cell and needs 1 more antigen-negative nonreactive cell)")]
    [InlineData(3, 3, 2, false, "Not met (3 + 3): needs 1 more antigen-negative nonreactive cell")]
    [InlineData(3, 1, 0, false, "Not met (3 + 3): needs 2 more antigen-positive reactive cells and needs 3 more antigen-negative nonreactive cells")]
    public void RuleStatus_IsExplicit(int required, int pos, int neg, bool met, string expected)
    {
        var st = new SuspectedStatistics
        {
            IdentificationRequired = required,
            PositiveAgPositiveCount = pos,
            NegativeAgNegativeCount = neg,
            MeetsIdentificationRule = met,
        };
        var check = LikelihoodScoringStage.CheckRule(st);
        Assert.Equal(expected, check.Status);
        Assert.Equal(met, check.MeetsLabRule);
    }

    [Fact]
    public void RuleStatus_NamesConflictingCells_WhenCountsAreMet()
    {
        var st = new SuspectedStatistics
        {
            IdentificationRequired = 3, PositiveAgPositiveCount = 3, NegativeAgNegativeCount = 3,
            MeetsIdentificationRule = false, ConflictingCells = { "Panel A cell 4" },
        };
        var check = LikelihoodScoringStage.CheckRule(st);
        Assert.False(check.MeetsThreePlusThree);
        Assert.Equal("Not met (3 + 3): 1 antigen-positive cell that should have reacted did not (Panel A cell 4)", check.Status);
    }

    [Fact]
    public void PriorTable_LoadsWithSource_AndRejectsBadTables()
    {
        var table = AntibodyPriorTable.Default;
        Assert.False(string.IsNullOrWhiteSpace(table.Source));
        Assert.Equal(0.25, table.PriorFor("anti-E").Prior);
        Assert.Equal(0.20, table.PriorFor("Anti-K").Prior);
        Assert.NotEqual(table.PriorFor("anti-K").Prior, table.PriorFor("anti-k").Prior);
        Assert.Equal((table.DefaultPrior, false), table.PriorFor("anti-Doa"));

        const string head = "{\"format\":\"hemoiq-antibody-priors\",\"version\":1,\"source\":\"x\",\"defaultPrior\":0.01,\"priors\":[";
        Assert.Throws<InvalidDataException>(() => AntibodyPriorTable.Parse(head + "{\"antibody\":\"anti-Q\",\"prior\":0.1}]}"));
        Assert.Throws<InvalidDataException>(() => AntibodyPriorTable.Parse(head +
            "{\"antibody\":\"anti-E\",\"prior\":0.1},{\"antibody\":\"anti-E\",\"prior\":0.2}]}"));
        Assert.Throws<InvalidDataException>(() => AntibodyPriorTable.Parse(head + "{\"antibody\":\"anti-E\",\"prior\":1.5}]}"));
    }

    [Fact]
    public void FullAnalysis_ShowsLikelihoodBesideFisher_InGridAndExplanation()
    {
        using var iso = new IsolatedDatabase();
        iso.Db.AddSpecimen("LR-1", "serum", null);
        var panelId = iso.Db.AddPanel("P", "L", "V", 6, null, false);
        iso.Db.LinkSpecimenPanel("LR-1", panelId);
        var cells = iso.Db.GetPanelCells(panelId);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "+", "-", "-", "-" }))
            iso.Db.UpdatePanelCellAntigen(cell.Id, "K", value);
        foreach (var (cell, value) in cells.Zip(new[] { "+", "+", "+", "+", "+", "+" }))
            iso.Db.UpdatePanelCellAntigen(cell.Id, "k", value);
        for (var i = 1; i <= 6; i++)
            iso.Db.SaveReaction("LR-1", panelId, i.ToString(), "0", "0", i <= 3 ? "3+" : "0", i <= 3 ? "NT" : "2+");

        var result = iso.Analyzer.AnalyzeSpecimen("LR-1");

        Assert.True(result.Suspected.ContainsKey("anti-K"));
        var lr = result.Likelihoods["anti-K"];
        Assert.True(lr.LikelihoodRatio > 1);
        var row = AnalysisRowMapper.SuspectedRows(result).Single(r => r.Antibody == "anti-K");
        Assert.Equal(lr.LikelihoodRatioDisplay, row.LikelihoodRatio);
        Assert.Equal(lr.PosteriorDisplay, row.Posterior);
        Assert.StartsWith(result.SuspectedStatistics["anti-K"].MeetsIdentificationRule ? "Meets" : "Not met", row.RuleStatus);
        var explanation = result.CandidateExplanations.Single(e => e.Antibody == "anti-K");
        Assert.Contains("Supporting evidence (likelihood model)", explanation.Narrative);
        Assert.Contains("Identification rule:", explanation.Narrative);
        Assert.Contains(result.StageTrace, t => t.Stage == "LikelihoodScoring");
    }

    // ── Hand-built anti-E context (as in AnalysisPipelineTests) ──────────

    private static readonly string[] Typed = { "K", "k", "E", "e" };

    private static void RunScoring(AnalysisContext context)
    {
        new RuleoutStage().Execute(context);
        new CandidateScoringStage().Execute(context);
        new IdentificationRuleStage().Execute(context);
    }

    private static PanelCell Cell(string number, params (string Antigen, string Value)[] antigens)
    {
        var cell = new PanelCell { PanelId = 1, CellNumber = number };
        foreach (var ag in Typed) cell.Antigens[ag] = "-";
        foreach (var (antigen, value) in antigens) cell.Antigens[antigen] = value;
        return cell;
    }

    private static Reaction Rx(string cell, string ahg) => new()
    {
        RunId = 10, PanelId = 1, CellNumber = cell, IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    private static AnalysisContext AntiEContext()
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
        var reactions = new List<Reaction> { Rx("1", "2+"), Rx("2", "2+"), Rx("3", "2+"), Rx("4", "0"), Rx("5", "0"), Rx("6", "0") };
        var run = new PanelRun { RunId = 10, PanelId = 1, SpecimenId = "HAND" };
        var context = new AnalysisContext("HAND", db: null, updateDb: false, settings: LabSettings.CreateDefault())
        {
            Reactions = reactions,
            Runs = new List<PanelRun> { run },
            Contexts = new Dictionary<int, RunContext> { [10] = new RunContext(run, typedAntigens: Typed) },
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(1, "Hand panel", cells);
        return context;
    }
}
