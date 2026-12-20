using HemoIQ.Models;
using HemoIQ.Tests.AntibodyStudy;
using HemoIQ.Tests.Infrastructure;

namespace HemoIQ.Tests;

/// <summary>
/// The identification rule (3 + 3) needs more than cell counts: a nonreactive cell that should
/// have reacted blocks it. Weak dosage antibodies still meet it. Reactivity another antibody
/// explains (anti-f beside anti-c) is left to the multiple-antibody separation criterion.
/// </summary>
public class IdentificationRuleConflictTests
{
    private static AnalysisResult Analyze(IsolatedDatabase iso, string panels, params StudyAb[] abs)
    {
        var scenario = new StudyScenario("ID-" + Guid.NewGuid().ToString("N")[..6], "test", "test",
            abs.Select(a => a.Name).ToArray(), abs, panels.Split(','));
        AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        return iso.Analyzer.AnalyzeSpecimen(AntibodyStudyRunner.SpecimenId(scenario));
    }

    [Fact]
    public void AntiF_BesideAntiC_IsLeftToTheSeparationCriterion()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, "D", new StudyAb("c", AbClass.IgG, "3+", "2+"));

        Assert.True(result.SuspectedStatistics["anti-c"].MeetsIdentificationRule);
        if (result.SuspectedStatistics.TryGetValue("anti-f", out var f) && f.MeetsIdentificationRule)
        {
            var sep = Assert.Single(result.SeparationEvaluations, e => e.Antibody == "anti-f");
            Assert.False(sep.MeetsCriterion);
            Assert.Contains("c", sep.Partners);
        }
    }

    [Fact]
    public void NonreactiveHomozygousCell_BlocksTheRule()
    {
        using var iso = new IsolatedDatabase();
        var scenario = new StudyScenario("ID-HOMO", "test", "test", new[] { "anti-E" },
            new[] { new StudyAb("E", AbClass.IgG, "3+", "2+") }, new[] { "C", "D" });
        var build = AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);
        Assert.True(iso.Analyzer.AnalyzeSpecimen(sid).SuspectedStatistics["anti-E"].MeetsIdentificationRule);

        // Panel C cell 4 is R2R2 (EE). Re-record it as nonreactive: the pattern no longer fits anti-E.
        iso.Db.SaveReactions(build.RunIds[(sid, "C")], new[] { new ReactionInput("4", "0", "0", "0", "2+") },
            "Repeat test nonreactive");
        var result = iso.Analyzer.AnalyzeSpecimen(sid);

        var e = result.SuspectedStatistics["anti-E"];
        Assert.True(e.PositiveAgPositiveCount >= 3 && e.NegativeAgNegativeCount >= 3);
        Assert.False(e.MeetsIdentificationRule);
        Assert.Single(e.ConflictingCells);
        Assert.Contains("cell 4", e.ConflictingCells[0]);
        Assert.Contains("did not react", e.IdentificationDetail);
        Assert.Contains(result.Suggestions, s => s.Contains("anti-E does not meet") && s.Contains("should react did not"));
    }

    [Fact]
    public void NonreactiveHeterozygousCell_IsDosageNotConflict()
    {
        using var iso = new IsolatedDatabase();
        var scenario = new StudyScenario("ID-HET", "test", "test", new[] { "anti-E" },
            new[] { new StudyAb("E", AbClass.IgG, "3+", "2+") }, new[] { "C", "D" });
        var build = AntibodyStudyRunner.BuildDatabase(iso.Db, new[] { scenario });
        var sid = AntibodyStudyRunner.SpecimenId(scenario);
        iso.Analyzer.AnalyzeSpecimen(sid);

        // Panel C cell 1 is R1Rz (Ee): a nonreactive heterozygous cell is dosage, not a conflict.
        iso.Db.SaveReactions(build.RunIds[(sid, "C")], new[] { new ReactionInput("1", "0", "0", "0", "2+") },
            "Repeat test nonreactive");
        var e = iso.Analyzer.AnalyzeSpecimen(sid).SuspectedStatistics["anti-E"];

        Assert.Empty(e.ConflictingCells);
        Assert.True(e.MeetsIdentificationRule, e.IdentificationDetail);
    }

    [Fact]
    public void WeakDosageAntibody_ReactingOnlyWithHomozygousCells_StillMeetsTheRule()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, "A,D", new StudyAb("Jka", AbClass.IgG, "1+", "0"));

        var jka = result.SuspectedStatistics["anti-Jka"];
        Assert.True(jka.MeetsIdentificationRule, jka.IdentificationDetail);
        Assert.Empty(jka.ConflictingCells);
    }

    [Fact]
    public void TwoTrueAntibodies_WithSeparateCells_BothMeetTheRule()
    {
        using var iso = new IsolatedDatabase();
        var result = Analyze(iso, "C,D", new StudyAb("E", AbClass.IgG, "3+", "2+"), new StudyAb("K", AbClass.IgG, "3+"));

        Assert.True(result.SuspectedStatistics["anti-E"].MeetsIdentificationRule);
        Assert.True(result.SuspectedStatistics["anti-K"].MeetsIdentificationRule);
    }
}
