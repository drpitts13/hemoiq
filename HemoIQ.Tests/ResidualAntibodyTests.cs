using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.AntibodyStudy;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The second pass over reactivity the leading antibody cannot explain: a second antibody whose
/// antigen-negative reactive cells come from the first (anti-K beside anti-Fya) is found, and the
/// pass adds nothing for a single antibody, an autoantibody, or daratumumab-like interference.
/// </summary>
public class ResidualAntibodyTests
{
    private static AnalysisResult Analyze(IsolatedDatabase iso, params StudyScenario[] scenarios)
    {
        AntibodyStudyRunner.BuildDatabase(iso.Db, scenarios);
        return iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenarios[0]));
    }

    private static StudyScenario Case(string panels, params StudyAb[] abs) =>
        new("T-" + Guid.NewGuid().ToString("N")[..6], "test", "test",
            abs.Where(a => !a.IsPanSpecific).Select(a => a.Name).ToArray(), abs,
            panels.Split(','));

    [Fact]
    public void AntiK_BesideAntiFya_IsFoundAmongTheFyaNegativeCells()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case("A",
            new StudyAb("K", AbClass.IgG, "3+"), new StudyAb("Fya", AbClass.IgG, "2+", "1+")));

        Assert.Contains("anti-Fya", result.Suspected.Keys);
        Assert.Contains("anti-K", result.Suspected.Keys);
        var finding = Assert.Single(result.ResidualFindings, f => f.Antibody == "anti-K");
        Assert.Contains("anti-Fya", finding.ExplainedBy);
        Assert.NotEmpty(finding.SupportingCells);
        Assert.Contains("Fya", finding.Explanation);
        Assert.False(result.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
        Assert.Contains(result.CandidateExplanations,
            e => e.Antibody == "anti-K" && e.ResidualNote.Length > 0 && e.Narrative.Contains("second pass"));
    }

    [Fact]
    public void AntiK_BesideColdAntiP1_IsFoundInTheMainList()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case("A,C",
            new StudyAb("P1", AbClass.IgM, "2+"), new StudyAb("K", AbClass.IgG, "3+")));

        Assert.Contains("anti-P1", result.Suspected.Keys);
        Assert.Contains("anti-K", result.Suspected.Keys);
        Assert.Contains(result.ResidualFindings, f => f.Antibody == "anti-K");
    }

    [Fact]
    public void AntiK_RemovedByDtt_IsFoundBesideAntiJkb()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case("A,A:DTT",
            new StudyAb("K", AbClass.IgG, "3+"), new StudyAb("Jkb", AbClass.IgG, "2+", "1+")));

        Assert.Contains("anti-Jkb", result.Suspected.Keys);
        Assert.Contains("anti-K", result.Suspected.Keys);
    }

    [Fact]
    public void SingleAntibody_AddsNothing()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case("A,D", new StudyAb("Fya", AbClass.IgG, "3+", "2+")));

        Assert.Empty(result.ResidualFindings);
    }

    [Fact]
    public void WarmAutoantibody_WithReactiveAutocontrol_IsNotSearched()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case("A,C",
            new StudyAb(StudyAb.WarmAuto, AbClass.IgG, "1+"), new StudyAb("E", AbClass.IgG, "3+", "2+")));

        Assert.Empty(result.ResidualFindings);
    }

    [Theory]
    [InlineData("C,C:DTT", "E")]
    [InlineData("A,A:DTT", "Jkb")]
    public void DaratumumabResolvedByDtt_AddsNoKellAntibody(string panels, string alloantigen)
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, Case(panels,
            new StudyAb(StudyAb.Dara, AbClass.IgG, "2+"), new StudyAb(alloantigen, AbClass.IgG, "3+", "2+")));

        Assert.Contains($"anti-{alloantigen}", result.Suspected.Keys);
        Assert.DoesNotContain(result.ResidualFindings, f => f.Antibody is "anti-k" or "anti-K" or "anti-Kpb" or "anti-Jsb");
    }

    [Fact]
    public void ResidualAntibody_IsStoredWithTheAnalysis()
    {
        using var iso = new IsolatedDatabase();
        var scenario = Case("A", new StudyAb("K", AbClass.IgG, "3+"), new StudyAb("Fya", AbClass.IgG, "2+", "1+"));
        Analyze(iso, scenario);

        var stored = iso.Db.GetSpecimenAntibodies(AntibodyStudyRunner.SpecimenId(scenario)).Select(a => a.Antibody);
        Assert.Contains("anti-K", stored);
    }
}
