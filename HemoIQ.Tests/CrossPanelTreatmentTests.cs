using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Services.Analysis;
using HemoIQ.ViewModels;

namespace HemoIQ.Tests;

/// <summary>
/// Item 21: an untreated panel of one lot and a ficin-treated panel of another, cells in a different
/// order. Cells are matched by antigen profile and the existing enzyme comparison runs on the pairs.
/// </summary>
public class CrossPanelTreatmentTests
{
    private static readonly string[] Typed = { "D", "C", "c", "E", "e", "K", "k", "Fya", "Fyb", "Jka", "Jkb", "S", "s", "M", "N" };

    // Antigen profiles in Typed order.
    private const string A = "++--+-++-+-+-+-";
    private const string B = "+-++--+++-+-+++";
    private const string C = "--+-++++-++++-+";
    private const string D = "--+-+-+-++--+++";
    private const string E = "+++-+-+++-+++++";
    private const string F = "--+-+-+--+-+-+-";

    private static PanelCell Cell(int panelId, string number, string profile)
    {
        var cell = new PanelCell { PanelId = panelId, CellNumber = number };
        for (var i = 0; i < Typed.Length; i++) cell.Antigens[Typed[i]] = profile[i] == '+' ? "+" : "-";
        return cell;
    }

    private static string Flip(string profile, string antigen)
    {
        var i = Array.IndexOf(Typed, antigen);
        var chars = profile.ToCharArray();
        chars[i] = chars[i] == '+' ? '-' : '+';
        return new string(chars);
    }

    private static Reaction Rx(int runId, int panelId, string cell, string ahg) => new()
    {
        RunId = runId, PanelId = panelId, CellNumber = cell, IS = "0", C37 = "0", AHG = ahg, CC = ahg == "0" ? "2+" : "NT",
    };

    /// <summary>
    /// Panel 1 (untreated, lot X): A B C D E F as cells 1-6. Panel 2 (ficin, lot Y): C A F B E' D as cells
    /// 1-6, where E' differs from E on S only. Anti-Fya: Fya+ cells (A, B, C, E) react untreated; ficin
    /// destroys Fya, so nothing reacts on panel 2.
    /// </summary>
    private static AnalysisContext TwoPanelContext(bool sameLotUntreatedToo = false)
    {
        var p1 = new List<PanelCell> { Cell(1, "1", A), Cell(1, "2", B), Cell(1, "3", C), Cell(1, "4", D), Cell(1, "5", E), Cell(1, "6", F) };
        var p2 = new List<PanelCell> { Cell(2, "1", C), Cell(2, "2", A), Cell(2, "3", F), Cell(2, "4", B), Cell(2, "5", Flip(E, "S")), Cell(2, "6", D) };
        var untreated = new PanelRun { RunId = 10, PanelId = 1, SpecimenId = "X", Label = "Untreated lot X" };
        var ficin = new PanelRun { RunId = 20, PanelId = 2, SpecimenId = "X", CellTreatment = CellTreatment.Ficin, Label = "Ficin lot Y" };
        var reactions = new List<Reaction>
        {
            Rx(10, 1, "1", "2+"), Rx(10, 1, "2", "2+"), Rx(10, 1, "3", "2+"), Rx(10, 1, "4", "0"), Rx(10, 1, "5", "2+"), Rx(10, 1, "6", "0"),
        };
        for (var i = 1; i <= 6; i++) reactions.Add(Rx(20, 2, i.ToString(), "0"));
        var runs = new List<PanelRun> { untreated, ficin };
        if (sameLotUntreatedToo)
        {
            var own = new PanelRun { RunId = 30, PanelId = 2, SpecimenId = "X", Label = "Untreated lot Y" };
            runs.Add(own);
            for (var i = 1; i <= 6; i++) reactions.Add(Rx(30, 2, i.ToString(), "0"));
        }
        var context = new AnalysisContext("X", db: null, updateDb: false, settings: LabSettings.CreateDefault())
        {
            Reactions = reactions,
            Runs = runs,
            Contexts = runs.ToDictionary(r => r.RunId, r => new RunContext(r, typedAntigens: Typed)),
            Antigens = Typed,
            ByRun = InputAssemblyStage.GroupByRun(reactions),
        };
        context.AddPanel(1, "Lot X", p1);
        context.AddPanel(2, "Lot Y", p2);
        context.Suspected["anti-Fya"] = 0.9;
        return context;
    }

    [Fact]
    public void CellsAreMatchedByProfile_NotByNumber()
    {
        var context = TwoPanelContext();
        var comparisons = CrossPanelTreatmentPairing.Build(context);

        var cmp = Assert.Single(comparisons.Values);
        Assert.Equal(20, cmp.TreatedRunId);
        Assert.Equal(10, cmp.UntreatedRunId);
        var map = cmp.Pairs.ToDictionary(p => p.TreatedCell, p => p.UntreatedCell);
        Assert.Equal(new Dictionary<string, string> { ["1"] = "3", ["2"] = "1", ["3"] = "6", ["4"] = "2", ["5"] = "5", ["6"] = "4" }, map);
        var oneOff = cmp.Pairs.Single(p => p.TreatedCell == "5");
        Assert.Equal(14, oneOff.AgreeingAntigens);
        Assert.Equal(15, oneOff.ComparedAntigens);
        Assert.Equal(new[] { "S" }, oneOff.DisagreeingAntigens);
        Assert.Equal("14/15 antigens agree", oneOff.MatchQuality);
        Assert.All(cmp.Pairs.Where(p => p.TreatedCell != "5"), p => Assert.Equal("15/15 antigens agree", p.MatchQuality));
        Assert.Empty(cmp.UnmatchedTreatedCells);
    }

    [Fact]
    public void FyaReactivityIsAbolished_AndTheEnzymeComparisonRunsOnThePairs()
    {
        var context = TwoPanelContext();
        new TreatmentInferenceStage().Execute(context);
        var result = new AnalysisResult { TreatmentInferences = context.TreatmentInferences };
        context.Result = result;
        new TreatmentComparisonStage().Execute(context);

        var cmp = Assert.Single(result.CrossPanelTreatmentComparisons);
        var fya = cmp.AntigenEffects.Single(e => e.Antigen == "Fya");
        Assert.Equal(4, fya.Lost);
        Assert.Equal(0, fya.Persisted);
        Assert.Equal("abolished", fya.Effect);
        Assert.Equal("destroyed", fya.ExpectedEffect);
        Assert.Contains("different panel", cmp.Summary);
        Assert.Contains("Not a diagnosis", cmp.Summary);

        var note = Assert.Single(result.ReactionPatterns, n => n.Kind == EnzymeTreatmentPatternClassifier.DestroyedKind);
        Assert.Contains("paired across panels by antigen profile", note.Explanation);
        Assert.Contains("1→2 (15/15 antigens agree)", note.Explanation);
        Assert.Contains("Not a diagnosis", note.Explanation);
        Assert.DoesNotContain(result.ReactionPatterns, n => n.Kind == EnzymeTreatmentPatternClassifier.UnpairedKind);
        // Treated cell 2 (profile A, Fya+) lost reactivity against untreated cell 1.
        Assert.Contains(result.TreatmentInferences, i => i.Antibody == "anti-Fya"
            && i.Observation.Contains("Cell 2: reactive untreated (untreated: Lot X cell 1, matched by antigen profile)", StringComparison.Ordinal));

        var rows = AnalysisRowMapper.CrossPanelPairRows(result);
        Assert.Equal(6, rows.Count);
        Assert.Contains(rows, r => r.TreatedCell == "Lot Y 5" && r.Disagreeing == "S");
        Assert.Contains("Fya: 4 lost", AnalysisRowMapper.CrossPanelText(result));
    }

    [Fact]
    public void SamePanelUntreatedRun_IsStillPreferred()
    {
        var context = TwoPanelContext(sameLotUntreatedToo: true);
        Assert.Empty(CrossPanelTreatmentPairing.Build(context));
    }

    [Fact]
    public void CellsThatDifferOnTooManyAntigens_AreNotMatched()
    {
        var t = Cell(2, "1", D);
        var u = Cell(1, "1", F);
        var (_, compared, disagree) = CrossPanelTreatmentPairing.ProfileAgreement(t, u);
        Assert.Equal(15, compared);
        Assert.True(disagree.Count > CrossPanelTreatmentPairing.MaximumDisagreeingAntigens);
        // Untyped antigens are not compared.
        var sparse = new PanelCell { CellNumber = "9" };
        sparse.SetAntigen("Fya", "+");
        Assert.Equal(1, CrossPanelTreatmentPairing.ProfileAgreement(sparse, Cell(1, "1", A)).Compared);
    }
}
