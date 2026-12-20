using HemoIQ.Models;
using HemoIQ.Services;
using HemoIQ.Tests.AntibodyStudy;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// Prewarming removes cold-reacting antibodies, so a nonreactive cell in a prewarmed run must not
/// rule out anti-M, anti-N, anti-P1, anti-Lea, anti-Leb or anti-Lua. Warm antibodies are still
/// ruled out from prewarmed testing.
/// </summary>
public class PrewarmRuleoutTests
{
    private static (AnalysisResult Result, StudyScenario Scenario) Analyze(IsolatedDatabase iso, string panels, params StudyAb[] abs)
    {
        var scenario = new StudyScenario("PW-" + Guid.NewGuid().ToString("N")[..6], "test", "test",
            abs.Select(a => a.Name).ToArray(), abs, panels.Split(','));
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        return (iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario)), scenario);
    }

    [Fact]
    public void ColdAntiM_IsNotRuledOut_ByNonreactivePrewarmedCells()
    {
        using var iso = new IsolatedDatabase();
        var (result, _) = Analyze(iso, "A,A:Prewarm",
            new StudyAb("M", AbClass.IgM, "2+", "1+"), new StudyAb("K", AbClass.IgG, "3+"));

        Assert.DoesNotContain("anti-M", result.RuledOut.Keys);
        Assert.False(result.DetailedRuleouts.TryGetValue("anti-M", out var cells) && cells.Count > 0);
        var gate = Assert.Single(result.GatedRuleouts, g => g.Antibody == "anti-M");
        Assert.Contains("prewarmed", gate.Reason);
        Assert.Contains("anti-M", result.Suspected.Keys);
        Assert.Contains(result.AdsorptionScoreExclusions, e => e.Contains("prewarmed") && e.Contains("anti-M"));
    }

    [Theory]
    [InlineData("N")]
    [InlineData("P1")]
    [InlineData("Leb")]
    public void OtherColdAntibodies_AreGatedOnPrewarmedRuns(string antigen)
    {
        using var iso = new IsolatedDatabase();
        var (result, _) = Analyze(iso, "A,A:Prewarm", new StudyAb(antigen, AbClass.IgM, "2+"));

        Assert.DoesNotContain($"anti-{antigen}", result.RuledOut.Keys);
        Assert.Contains(result.GatedRuleouts, g => g.Antibody == $"anti-{antigen}" && g.Reason.Contains("prewarmed"));
    }

    [Fact]
    public void WarmAntibodies_AreStillRuledOut_FromPrewarmedCells()
    {
        using var iso = new IsolatedDatabase();
        var (result, _) = Analyze(iso, "A:Prewarm", new StudyAb("E", AbClass.IgG, "3+", "2+"));

        Assert.Contains("anti-E", result.Suspected.Keys);
        Assert.Contains("anti-Fya", result.RuledOut.Keys);
        Assert.DoesNotContain(result.GatedRuleouts, g => g.Antibody == "anti-Fya");
    }

    [Fact]
    public void RemovableList_IsOnlyForPrewarmedSerum()
    {
        Assert.Contains("anti-M", AntigenTreatmentEffects.GetPrewarmRemovedAntibodies(SerumTreatment.Prewarmed));
        Assert.Empty(AntigenTreatmentEffects.GetPrewarmRemovedAntibodies(SerumTreatment.None));
        Assert.Empty(AntigenTreatmentEffects.GetPrewarmRemovedAntibodies(SerumTreatment.AlloAdsorptionR1R1));
        Assert.True(new RunContext(new PanelRun { SerumTreatment = SerumTreatment.Prewarmed }).PrewarmRemoves("Anti-M"));
        Assert.False(new RunContext(new PanelRun { SerumTreatment = SerumTreatment.Prewarmed }).PrewarmRemoves("anti-E"));
    }
}
