using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Beta-site report: anti-E, anti-K and anti-Fya on four panels, every other antibody ruled out except a
/// low-frequency one, yet only anti-E was identified. Each antibody's reactive cells counted against the others as
/// "antigen-negative but reactive", so anti-K and anti-Fya scored low. Each antibody is now also scored apart from
/// cells another suspected antibody explains.
/// </summary>
[Collection("PersistentDatabase")]
public class MultipleAntibodyScoringTests
{
    private const string Accession = "MULTI";

    // Four 11-cell panels, 44 cells. Reactive: every cell carrying E, K or Fya. Some cells carry one of the three
    // (E only, K only, Fya only: the separation cells), others two. Cell 4 also carries Cw (low-frequency, not ruled
    // out). The rest are typed so that every other common antibody is ruled out.
    private static readonly string[] TypeA = { "D", "C", "e", "k", "Fyb", "Jka", "M", "S", "Lea", "P1", "Lub", "Kpb", "Jsb" };
    private static readonly string[] TypeB = { "c", "e", "k", "Fyb", "Jkb", "N", "s", "Leb", "Lua", "Kpa", "Jsa" };

    private static bool HasE(int i) => i % 4 == 0 || i % 7 == 1;
    private static bool HasK(int i) => i % 8 == 3 || i == 21;
    private static bool HasFya(int i) => i % 3 == 2 || i % 5 == 4;

    private static void Seed(IsolatedDatabase iso, Func<int, bool> reactive)
    {
        iso.Db.AddSpecimen(Accession, "serum", null);
        var idx = 0;
        for (var p = 0; p < 4; p++)
        {
            var panel = iso.Db.AddPanel($"Panel {p + 1}", $"LOT{p}", "V", 11, null, false, startTypedNegative: true);
            iso.Db.LinkSpecimenPanel(Accession, panel);
            var run = iso.Db.AddPanelRun(Accession, panel, CellTreatment.None, SerumTreatment.None, $"Panel {p + 1}");
            foreach (var cell in iso.Db.GetPanelCells(panel))
            {
                var i = idx++;
                var pos = new List<string>();
                if (HasE(i)) pos.AddRange(new[] { "E", "c", "k", "Fyb" });
                if (HasK(i)) pos.AddRange(new[] { "K", "e" });
                if (HasFya(i)) pos.AddRange(new[] { "Fya", "e", "k" });
                if (pos.Count == 0) pos.AddRange(i % 2 == 0 ? TypeA : TypeB);
                if (i == 4) pos.Add("Cw");
                foreach (var ag in pos.Distinct()) iso.Db.UpdatePanelCellAntigen(cell.Id, ag, "+");
                var r = reactive(i);
                iso.Db.SaveReaction(run, cell.CellNumber, "0", "0", r ? "2+" : "0", r ? "NT" : "2+");
            }
        }
    }

    private static AnalysisResult Analyze(Func<int, bool> reactive, double threshold = 0.5)
    {
        var saved = AppSettings.Current.ProbabilityThreshold;
        AppSettings.Current.ProbabilityThreshold = threshold;
        try
        {
            using var iso = new IsolatedDatabase();
            Seed(iso, reactive);
            return iso.Analyzer.AnalyzeSpecimen(Accession, updateDb: false);
        }
        finally
        {
            AppSettings.Current.ProbabilityThreshold = saved;
        }
    }

    private static AnalysisResult Triple(double threshold = 0.5) =>
        Analyze(i => HasE(i) || HasK(i) || HasFya(i), threshold);

    [Fact]
    public void TheScenario_HasSeparationCellsForEachAntibody_AndRulesOutTheRest()
    {
        var cells = Enumerable.Range(0, 44).ToList();
        Assert.Contains(cells, i => HasE(i) && !HasK(i) && !HasFya(i));
        Assert.Contains(cells, i => !HasE(i) && HasK(i) && !HasFya(i));
        Assert.Contains(cells, i => !HasE(i) && !HasK(i) && HasFya(i));
        var result = Triple();
        foreach (var ab in new[] { "anti-D", "anti-C", "anti-c", "anti-e", "anti-k", "anti-Fyb", "anti-Jka", "anti-Jkb",
                     "anti-M", "anti-N", "anti-S", "anti-s", "anti-Lea", "anti-Leb", "anti-P1" })
            Assert.True(result.RuledOut.ContainsKey(ab), ab + " should be ruled out");
        Assert.False(result.RuledOut.ContainsKey("anti-Cw"));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.8)]
    [InlineData(0.9)]
    [InlineData(0.95)]
    public void AllThreeAntibodies_AreSuspectedAndMeetTheIdRule(double threshold)
    {
        var result = Triple(threshold);
        foreach (var ab in new[] { "anti-E", "anti-K", "anti-Fya" })
        {
            Assert.True(result.Suspected.TryGetValue(ab, out var score), ab + " should be suspected");
            Assert.True(score > threshold, $"{ab} scored {score}");
            Assert.True(result.SuspectedStatistics[ab].MeetsIdentificationRule, ab);
        }
    }

    [Fact]
    public void EachScore_NamesTheOtherAntibodiesWhoseCellsWereLeftOut()
    {
        var stats = Triple().SuspectedStatistics;
        Assert.Equal(new[] { "anti-E", "anti-Fya" }, stats["anti-K"].ScoredApartFrom);
        Assert.Equal(new[] { "anti-E", "anti-K" }, stats["anti-Fya"].ScoredApartFrom);
        Assert.Equal(new[] { "anti-Fya", "anti-K" }, stats["anti-E"].ScoredApartFrom);
        Assert.True(stats["anti-K"].CellsExplainedByOthers > 0);
        Assert.StartsWith("anti-E, anti-Fya (", stats["anti-K"].ScoredApartLabel);
        Assert.StartsWith("  Scored apart from anti-E, anti-Fya (", stats["anti-K"].ScoredApartNote);
    }

    [Fact]
    public void RuledOutAntibodies_NeverExplainCells()
    {
        // c, e, k and Fyb ride on the E, K and Fya cells but are ruled out, so they are not named.
        var stats = Triple().SuspectedStatistics;
        Assert.All(stats.Values.SelectMany(s => s.ScoredApartFrom),
            ab => Assert.Contains(ab, new[] { "anti-E", "anti-K", "anti-Fya" }));
    }

    [Fact]
    public void TheIdRule_StillCountsEveryAntigenPositiveReactiveCell()
    {
        var stats = Triple().SuspectedStatistics["anti-K"];
        Assert.Equal(Enumerable.Range(0, 44).Count(HasK), stats.PositiveAgPositiveCount);
    }

    [Fact]
    public void ALowFrequencyAntigenNotRuledOut_IsNotSuspected()
    {
        // Cw is on one reactive cell, whose reaction anti-E and anti-Fya already explain.
        var result = Triple();
        Assert.False(result.Suspected.ContainsKey("anti-Cw"));
    }

    [Fact]
    public void ASingleAntibody_IsScoredAsBefore()
    {
        var result = Analyze(HasE);
        Assert.Equal(new[] { "anti-E" }, result.Suspected.Keys);
        Assert.Empty(result.SuspectedStatistics["anti-E"].ScoredApartFrom);
        Assert.Equal("-", result.SuspectedStatistics["anti-E"].ScoredApartLabel);
        Assert.Equal("", result.SuspectedStatistics["anti-E"].ScoredApartNote);
    }

    [Fact]
    public void TwoAntibodies_BothIdentified()
    {
        var result = Analyze(i => HasK(i) || HasFya(i), threshold: 0.9);
        Assert.True(result.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
        Assert.True(result.SuspectedStatistics["anti-Fya"].MeetsIdentificationRule);
        Assert.Equal(new[] { "anti-Fya" }, result.SuspectedStatistics["anti-K"].ScoredApartFrom);
        Assert.False(result.Suspected.ContainsKey("anti-E"));
    }

    [Fact]
    public void ScoringApart_NeverLowersAScore_AndSkipsAntigensDestroyedOnTheRun()
    {
        var src = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Services", "AntibodyAnalyzer.cs"));
        Assert.Contains("a.Combined > score.Value.Combined", src);
        var explains = src[src.IndexOf("private static bool ExplainsReaction(")..];
        explains = explains[..explains.IndexOf(';')];
        Assert.Contains("AntigenEffect.Destroyed", explains);
        Assert.Contains("ctx.TypesAntigen(antigen)", explains);
    }

    [Fact]
    public void TheAnalysisGridReportAndExplain_ShowWhatWasLeftOut()
    {
        var xaml = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Views", "AnalysisView.xaml"));
        Assert.Contains("Header=\"Scored apart from\" Binding=\"{Binding ScoredApartFrom}\"", xaml);
        var vm = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "ViewModels", "AnalysisViewModel.cs"));
        Assert.Contains("ScoredApartFrom = stats?.ScoredApartLabel", vm);
        Assert.Contains("{stats.IdentificationDetail}{stats.ScoredApartNote}", vm);
        var report = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Services", "ReportService.cs"));
        Assert.Contains("{stats.IdentificationDetail}{stats.ScoredApartNote}", report);
        var explainer = File.ReadAllText(Path.Combine(Repo(), "HemoIQ", "Services", "AnalysisExplainer.cs"));
        Assert.Contains("stats.IdentificationDetail + stats.ScoredApartNote", explainer);
    }

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "HemoIQ", "HemoIQ.csproj"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
